"""Prepare one MSIX submission. Network access requires an explicit --publish."""

import argparse
import csv
import http.client
import json
import os
from pathlib import Path
import re
import time
from urllib.parse import urlencode, urlsplit
from zipfile import ZipFile


ROOT = Path(__file__).resolve().parents[2]
ASSETS = ROOT / "docs/store-assets/partner-center-upload"
LANGUAGES = "da-dk de-de en-us es-es fi-fi fr-fr it-it pl-pl pt-pt ru-ru sv-se tr-tr uk-ua".split()
STORE = "https://manage.devcenter.microsoft.com"


def prepare(package, destination, assets=ASSETS):
    """Use the same Partner Center CSV and screenshots as the manual import."""
    with (assets / "listingData.csv").open(encoding="utf-8-sig", newline="") as stream:
        reader = csv.DictReader(stream)
        if sorted(reader.fieldnames[4:]) != LANGUAGES:
            raise ValueError("Expected all 13 RouterTray languages in listingData.csv")
        fields = {}
        for row in reader:
            if row["Field"] in fields:
                raise ValueError(f"Duplicate field {row['Field']}")
            fields[row["Field"]] = row

    listings = {}
    files = {package.name: package}
    for language in LANGUAGES:
        def required(key, limit):
            text = (fields.get(key, {}).get(language) or "").strip()
            if not text or len(text) > limit:
                raise ValueError(f"Missing or oversized {key} for {language} (limit {limit})")
            return text

        images = []
        listings[language] = {
            "title": required("Title", 256),
            "description": required("Description", 10000),
            "shortDescription": required("ShortDescription", 1000),
            "releaseNotes": required("ReleaseNotes", 1500),
            "images": images,
        }
        slots = sorted(int(match[1]) for key, row in fields.items()
                       if (match := re.fullmatch(r"DesktopScreenshot(\d+)", key)) and row[language])
        if not 6 <= len(slots) <= 10 or slots != list(range(1, len(slots) + 1)):
            raise ValueError(f"Expected 6 to 10 consecutive screenshots for {language}")
        seen = set()
        for index in slots:
            relative = required(f"DesktopScreenshot{index}", 1024)
            path = (assets.parent / relative).resolve(strict=True)
            folder = assets / "screenshots" / language
            if (str(path.parent).lower() != str(folder).lower() or path.suffix.lower() != ".png"
                    or path in seen or not path.is_file()):
                raise ValueError(f"Invalid or duplicate screenshot for {language}: {relative}")
            seen.add(path)
            name = f"{package.stem}-{language}-{index:02}.png"
            files[name] = path
            images.append({
                "fileName": name, "imageType": "Screenshot", "fileStatus": "PendingUpload",
                "description": required(f"DesktopScreenshotCaption{index}", 200),
            })

    destination.mkdir(parents=True, exist_ok=True)
    archive = destination / f"{package.stem}.zip"
    with ZipFile(archive, "w") as upload:
        for name, source in files.items():
            upload.write(source, name)
    changes = {
        "targetPublishMode": "Immediate",
        "applicationPackages": [{
            "fileName": package.name, "fileStatus": "PendingUpload",
            "minimumDirectXVersion": "None", "minimumSystemRam": "None",
        }],
        "listings": listings,
    }
    (destination / "listings.json").write_text(
        json.dumps(changes, indent=2, ensure_ascii=False), encoding="utf-8")
    print(f"Prepared {package.name}, {len(listings)} listings and {len(files) - 1} screenshots.")
    return changes, archive


def update_draft(draft, changes):
    # Partner Center copies the previous submission, including any publishing hold.
    draft["targetPublishMode"] = changes["targetPublishMode"]
    draft.pop("targetPublishDate", None)

    for package in draft["applicationPackages"]:
        package["fileStatus"] = "PendingDelete"
    draft["applicationPackages"].extend(changes["applicationPackages"])
    listings = draft["listings"]
    keys = {key.lower(): key for key in listings}
    for language, local in changes["listings"].items():
        listing = listings.setdefault(keys.get(language, language), {"platformOverrides": {}})
        base = listing.setdefault("baseListing", {})
        base.setdefault("title", local["title"])
        for field in ("description", "shortDescription", "releaseNotes"):
            base[field] = local[field]
        images = base.get("images") or []
        for image in images:
            if image["imageType"] == "Screenshot":
                image["fileStatus"] = "PendingDelete"
        base["images"] = images + local["images"]


def request(method, url, headers, body=None):
    # Never log the SAS URL, token, request body or raw service response.
    target = urlsplit(url)
    connection = http.client.HTTPSConnection(target.hostname, timeout=600, blocksize=1024 * 1024)
    try:
        connection.request(method, target.path + ("?" + target.query if target.query else ""),
                           body=body, headers=headers)
        response = connection.getresponse()
        data = response.read()
        if not 200 <= response.status < 300:
            reference = response.getheader("MS-CorrelationId") or response.getheader("x-ms-request-id")
            error = ConnectionError if response.status in (408, 429) or response.status >= 500 else RuntimeError
            raise error(f"{method} {target.hostname}{target.path} failed "
                        f"(HTTP {response.status}, request ID {reference})")
        return json.loads(data) if data else {}
    finally:
        connection.close()


def upload_archive(url, archive):
    target = urlsplit(url)
    if (target.scheme != "https" or not (target.hostname or "").endswith(".blob.core.windows.net")
            or not target.query):
        raise ValueError("Partner Center did not provide a valid Azure Blob upload URL")
    # The SAS may use an old signing version with a 64 MiB Put Blob limit.
    # Select a modern REST version independently and stream the ZIP from disk.
    if "api-version=" not in target.query:
        url += "&api-version=2021-12-02"
    headers = {"x-ms-blob-type": "BlockBlob", "Content-Type": "application/zip",
               "Content-Length": str(archive.stat().st_size)}
    # Only the blob PUT is retried. Never repeat creation or commit on timeout.
    for attempt in range(3):
        with archive.open("rb") as stream:
            try:
                request("PUT", url, headers, stream)
                return
            except (ConnectionError, TimeoutError, http.client.IncompleteRead):
                if attempt == 2:
                    raise
                time.sleep(5 * (attempt + 1))


def publish(changes, archive):
    # https://learn.microsoft.com/windows/uwp/monetize/manage-app-submissions
    tenant = os.environ["PARTNER_CENTER_TENANT_ID"]
    token = request("POST", f"https://login.microsoftonline.com/{tenant}/oauth2/token",
                    {"Content-Type": "application/x-www-form-urlencoded"}, urlencode({
                        "grant_type": "client_credentials", "resource": STORE,
                        "client_id": os.environ["PARTNER_CENTER_CLIENT_ID"],
                        "client_secret": os.environ["PARTNER_CENTER_CLIENT_SECRET"],
                    }))["access_token"]
    headers = {"Authorization": f"Bearer {token}", "Content-Type": "application/json"}
    app_url = f"{STORE}/v1.0/my/applications/{os.environ['STORE_PRODUCT_ID']}"
    app = request("GET", app_url, headers)
    if app["packageIdentityName"] != os.environ["STORE_IDENTITY_NAME"]:
        raise RuntimeError("STORE_PRODUCT_ID does not match STORE_IDENTITY_NAME")
    if app.get("pendingApplicationSubmission"):
        raise RuntimeError("An existing submission is pending. Resolve it in Partner Center before retrying.")
    if not app.get("lastPublishedApplicationSubmission"):
        raise RuntimeError("Complete the first submission in Partner Center before using the API.")

    draft = request("POST", app_url + "/submissions", headers)
    url = f"{app_url}/submissions/{draft['id']}"
    print(f"Created Partner Center submission {draft['id']}.", flush=True)
    update_draft(draft, changes)
    updated = request("PUT", url, headers, json.dumps(draft, ensure_ascii=False).encode("utf-8"))
    if updated.get("targetPublishMode") != "Immediate":
        raise RuntimeError(f"Partner Center did not confirm Immediate publishing for submission {draft['id']}.")
    print("Partner Center confirmed automatic publishing after certification.", flush=True)
    upload_archive(draft["fileUploadUrl"], archive)
    request("POST", url + "/commit", headers)

    # Wait for Partner Center to accept the upload, not the full certification.
    for _ in range(60):
        result = request("GET", url + "/status", headers)
        status = result["status"]
        if status in ("PreProcessing", "Certification", "Release", "PendingPublication",
                      "Publishing", "Published"):
            print(f"Partner Center accepted submission {draft['id']}. Status: {status}.")
            return
        if status not in ("PendingCommit", "CommitStarted"):
            errors = (result.get("statusDetails") or {}).get("errors") or []
            codes = [item.get("code") for item in errors]
            raise RuntimeError(f"Submission {draft['id']} returned {status} ({codes}). Check Partner Center.")
        time.sleep(10)
    raise TimeoutError(f"Commit still pending. Check submission {draft['id']} before retrying.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--publish", action="store_true")
    args = parser.parse_args()
    version = os.environ["STORE_VERSION"]
    if not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+\.0", version):
        parser.error("Expected STORE_VERSION in Major.Minor.Build.0 format")
    package = ROOT / "artifacts/store" / f"RouterTray_{version}.msixupload"
    changes, archive = prepare(package, ROOT / "artifacts/store-submission")
    if args.publish:
        publish(changes, archive)
