"""Offline tests for the exact files and requests used by the Store workflows."""

import csv
import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
from zipfile import ZipFile

import store_submission as store


class SubmissionTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        temp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(temp.cleanup)
        cls.folder = Path(temp.name)
        cls.package = cls.folder / "RouterTray_2.0.0.0.msixupload"
        cls.package.write_bytes(b"test package")
        cls.changes, cls.archive = store.prepare(cls.package, cls.folder)

    def setUp(self):
        self.enterContext(patch.dict(os.environ, {
            "STORE_PRODUCT_ID": "product", "STORE_IDENTITY_NAME": "RouterTray",
            "PARTNER_CENTER_TENANT_ID": "tenant", "PARTNER_CENTER_CLIENT_ID": "client",
            "PARTNER_CENTER_CLIENT_SECRET": "secret",
        }))
        self.request = self.enterContext(patch.object(store, "request"))
        self.enterContext(patch.object(store.time, "sleep"))
        self.app = {"packageIdentityName": "RouterTray", "lastPublishedApplicationSubmission": {"id": "1"}}
        self.draft = {
            "id": "2", "fileUploadUrl": "https://test.blob.core.windows.net/upload?sig=test",
            "applicationPackages": [{"fileName": "previous.msixupload", "fileStatus": "Uploaded"}],
            "listings": {"ru-RU": {"baseListing": {
                "title": "Existing title", "keywords": ["router"],
                "images": [{"imageType": kind, "fileStatus": "Uploaded"} for kind in ("Icon", "Screenshot")],
            }}},
            "targetPublishMode": "Manual",
            "pricing": {"basePriceId": "Free"},
        }
        self.start = [{"access_token": "token"}, self.app, self.draft, {"targetPublishMode": "Immediate"}]

    def test_preview_matches_every_localized_file_and_text(self):
        with (store.ASSETS / "listingData.csv").open(encoding="utf-8-sig", newline="") as stream:
            fields = {row["Field"]: row for row in csv.DictReader(stream)}
        preview = json.loads((self.folder / "listings.json").read_text(encoding="utf-8"))
        self.assertEqual(preview, self.changes)
        self.assertEqual(preview["targetPublishMode"], "Immediate")
        self.assertEqual(len(preview["listings"]), 13)
        with ZipFile(self.archive) as archive:
            expected_count = sum(len(listing["images"]) for listing in preview["listings"].values())
            self.assertEqual(len(set(archive.namelist())), 1 + expected_count)
            self.assertEqual(archive.read(preview["applicationPackages"][0]["fileName"]), b"test package")
            for lang, listing in preview["listings"].items():
                for key in ("Description", "ShortDescription", "ReleaseNotes"):
                    self.assertEqual(listing[key[0].lower() + key[1:]], fields[key][lang].strip())
                sources = [fields[f"DesktopScreenshot{i}"][lang] for i in range(1, 11)]
                self.assertEqual(len(listing["images"]), sum(bool(source) for source in sources))
                for i, image in enumerate(listing["images"], 1):
                    source = store.ASSETS.parent / fields[f"DesktopScreenshot{i}"][lang]
                    self.assertEqual(archive.read(image["fileName"]), source.read_bytes())
                    self.assertEqual(image["description"], fields[f"DesktopScreenshotCaption{i}"][lang].strip())

    def test_missing_translation_fails_offline(self):
        with (store.ASSETS / "listingData.csv").open(encoding="utf-8-sig") as stream:
            rows = list(csv.DictReader(stream))
        next(row for row in rows if row["Field"] == "ShortDescription")["da-dk"] = " "
        with (self.folder / "listingData.csv").open("w", encoding="utf-8", newline="") as stream:
            writer = csv.DictWriter(stream, rows[0].keys())
            writer.writeheader()
            writer.writerows(rows)
        with self.assertRaisesRegex(ValueError, "ShortDescription for da-dk"):
            store.prepare(self.package, self.folder, self.folder)
        self.request.assert_not_called()

    def test_submission_overrides_manual_hold_and_replaces_desktop_screenshots(self):
        self.request.side_effect = self.start + [{}, {}, {"status": "CommitStarted"}, {"status": "PreProcessing"}]
        store.publish(self.changes, self.archive)
        calls = [call.args for call in self.request.call_args_list]
        self.assertEqual([call[0] for call in calls], ["POST", "GET", "POST", "PUT", "PUT", "POST", "GET", "GET"])
        self.assertTrue(calls[3][1].endswith("/applications/product/submissions/2"))
        submitted = json.loads(calls[3][3])
        self.assertEqual(submitted["targetPublishMode"], "Immediate")
        self.assertEqual(submitted["pricing"], {"basePriceId": "Free"})
        self.assertEqual([p["fileStatus"] for p in submitted["applicationPackages"]], ["PendingDelete", "PendingUpload"])
        self.assertEqual(len(submitted["listings"]), 13)
        base = submitted["listings"]["ru-RU"]["baseListing"]
        self.assertEqual(base["title"], "Existing title")
        self.assertEqual(base["keywords"], ["router"])
        self.assertEqual(base["images"][0]["fileStatus"], "Uploaded")
        self.assertEqual(base["images"][1]["fileStatus"], "PendingDelete")
        self.assertEqual(base["images"][2:], self.changes["listings"]["ru-ru"]["images"])
        self.assertEqual(base["releaseNotes"], self.changes["listings"]["ru-ru"]["releaseNotes"])
        self.assertEqual(calls[4][3].name, str(self.archive))
        self.assertNotIn("Authorization", calls[4][2])
        self.assertEqual(calls[5][1], calls[3][1] + "/commit")
        self.assertEqual(calls[6][1], calls[3][1] + "/status")

    def test_previous_publication_date_is_not_reused(self):
        self.draft.update(targetPublishMode="SpecificDate", targetPublishDate="2030-01-01T00:00:00Z")
        store.update_draft(self.draft, self.changes)
        self.assertEqual(self.draft["targetPublishMode"], "Immediate")
        self.assertNotIn("targetPublishDate", self.draft)

    def test_unconfirmed_publication_mode_stops_before_upload_and_commit(self):
        self.request.side_effect = self.start[:-1] + [{"targetPublishMode": "Manual"}]
        with self.assertRaisesRegex(RuntimeError, "Immediate"):
            store.publish(self.changes, self.archive)
        self.assertEqual(self.request.call_count, 4)

    def test_pending_submission_is_untouched(self):
        self.app["pendingApplicationSubmission"] = {"id": "manual"}
        self.request.side_effect = self.start
        with self.assertRaisesRegex(RuntimeError, "existing submission"):
            store.publish(self.changes, self.archive)
        self.assertEqual(self.request.call_count, 2)

    def test_wrong_product_cannot_create_a_draft(self):
        self.app["packageIdentityName"] = "OtherApp"
        self.request.side_effect = self.start
        with self.assertRaisesRegex(RuntimeError, "STORE_PRODUCT_ID"):
            store.publish(self.changes, self.archive)
        self.assertEqual(self.request.call_count, 2)

    def test_temporary_upload_error_retries_only_the_blob(self):
        self.request.side_effect = self.start + [TimeoutError(), {}, {}, {"status": "Certification"}]
        store.publish(self.changes, self.archive)
        calls = [call.args for call in self.request.call_args_list]
        self.assertEqual(calls[4][:3], calls[5][:3])
        self.assertIsNot(calls[4][3], calls[5][3])
        self.assertEqual(calls[6][1], calls[3][1] + "/commit")

    def test_upload_failure_never_commits(self):
        self.request.side_effect = self.start + [OSError("upload failed")]
        with self.assertRaisesRegex(OSError, "upload failed"):
            store.publish(self.changes, self.archive)
        self.assertEqual(self.request.call_count, 5)

    def test_commit_failure_fails_the_job(self):
        self.request.side_effect = self.start + [{}, {}, {"status": "CommitFailed"}]
        with self.assertRaisesRegex(RuntimeError, "CommitFailed"):
            store.publish(self.changes, self.archive)


if __name__ == "__main__":
    unittest.main()
