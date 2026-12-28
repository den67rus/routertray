<p align="center">
  <strong>English</strong> · <a href="README_RU.md">Русский</a>
</p>

<h1 align="center">
  <img src="docs/images/routertray-icon.png" width="52" height="52" align="middle" alt="">
  &nbsp;RouterTray
</h1>

<p align="center">
  Switch Keenetic and Netcraze access policies for individual devices from the Windows system tray.
</p>

<p align="center">
  <a href="https://apps.microsoft.com/store/detail/9NXKRM5GTXD8"><img src="https://get.microsoft.com/images/en-us%20dark.svg" alt="Get RouterTray from Microsoft Store" width="220" align="middle"></a>
  &nbsp;&nbsp;&nbsp;
  <a href="https://github.com/den67rus/routertray/releases">GitHub&nbsp;releases</a>
</p>

<p align="center">
  <a href="#quick-start">Quick start</a> · <a href="#troubleshooting">Troubleshooting</a>
</p>

---

<p align="center">
  <a href="docs/store-assets/partner-center-upload/screenshots/en-US/01-routes.png"><img src="docs/store-assets/partner-center-upload/screenshots/en-US/01-routes.png" width="924" alt="One router. Different routes. The PC uses the default policy, the TV uses the home VPN, and the laptop uses the work VPN."></a>
</p>

<p align="center">
  <sub>Windows · x64 / x86 / ARM64 · <a href="LICENSE">MIT</a></sub>
</p>

<details>
<summary><strong>See more screenshots</strong> · Devices, profiles, setup and themes</summary>

<p align="center">
  <a href="docs/store-assets/partner-center-upload/screenshots/en-US/02-television.png"><img src="docs/store-assets/partner-center-upload/screenshots/en-US/02-television.png" width="924" alt="Select a VPN policy for the TV while keeping the PC on its usual connection."></a>
</p>
<p align="center">
  <a href="docs/store-assets/partner-center-upload/screenshots/en-US/03-pinned.png"><img src="docs/store-assets/partner-center-upload/screenshots/en-US/03-pinned.png" width="49%" alt="Find the TV in All devices and pin it to the tray menu."></a>
  <a href="docs/store-assets/partner-center-upload/screenshots/en-US/04-profiles.png"><img src="docs/store-assets/partner-center-upload/screenshots/en-US/04-profiles.png" width="49%" alt="Automatically select a router profile when you connect to a linked network."></a>
</p>
<p align="center">
  <a href="docs/store-assets/partner-center-upload/screenshots/en-US/05-setup.png"><img src="docs/store-assets/partner-center-upload/screenshots/en-US/05-setup.png" width="49%" alt="The three-step setup wizard detects a router on Wi-Fi."></a>
  <a href="docs/store-assets/partner-center-upload/screenshots/en-US/06-themes.png"><img src="docs/store-assets/partner-center-upload/screenshots/en-US/06-themes.png" width="49%" alt="The same tray menu in the dark and light Windows themes."></a>
</p>

</details>

## Features

- **Choose a policy for each device.** Use the quick menu for this PC or find a registered device by name, IP, or MAC address.
- **Pin frequently used devices.** View and change their policies in the tray menu. Each router profile has its own pins.
- **Work with several routers.** Create a separate profile with its own settings for home, work, or another network.
- **Select the profile automatically.** Bind a profile to a Windows network, and RouterTray will switch to it when you connect.
- **Find the router through the gateway.** When signing in with a password, leave the URL empty to use the selected network interface's gateway.
- **Use the right adapter.** Let RouterTray choose automatically, or select Ethernet, Wi-Fi, or another interface yourself.
- **Sign in with a password or token.** Tokens require firmware 5.2 or later and HTTPS.
- **Keep secrets out of plain text.** Passwords and tokens are protected with Windows DPAPI.
- **Start with Windows if you want.**
- **Stay up to date automatically.**

> [!NOTE]
> RouterTray switches existing Keenetic or Netcraze policies for the MAC address of your PC's network adapter or a selected device. The app itself does not route traffic.

## Tray controls

Right-click the tray icon to see the active profile, network adapter, PC policy and pinned devices. The menu follows the Windows app theme and accent color. On Windows 11 version 22H2 and later, it uses the system acrylic backdrop when transparency effects are enabled.

<p align="center">
  <img src="docs/images/tray-menu.png" width="344" alt="RouterTray menu in the light theme">
  <img src="docs/images/tray-menu-dark.png" width="344" alt="RouterTray menu in the dark theme">
</p>

| Action | Result |
| --- | --- |
| **Left-click the tray icon** | Opens the quick policy picker. |
| **Right-click → router name** | Open the automatic selection switch and list of router profiles. |
| **Right-click → Interface** | Choose the network adapter RouterTray will use. |
| **Right-click → PC policy** | Expand the list of policies for this PC. |
| **Right-click → All devices** | Search by name, IP, or MAC address and select a device to change its policy. |
| **All devices → pin icon next to a device** | The device and its current policy appear below All devices in the active profile's menu. |
| **Right-click → Settings** | Open profile and application settings. |
| **Right-click → About** | View information about RouterTray. |
| **Right-click → Exit** | Quit RouterTray. |

Select a pinned device to change its policy. To remove a shortcut, right-click its row and choose **Unpin**, or click the blue pin in the device list. Unpinning leaves the policy on the router unchanged. A left-click on the tray icon always opens the policy menu for this PC.

If a profile has no pinned devices, a tip appears below **All devices**. Closing it hides it until you reopen the menu. To hide the whole section across all profiles, open **Settings → Application**, turn off **Show devices in the tray menu**, and select **Save**. Each profile keeps its pinned devices.

## Router profiles

A router profile stores the connection details for one router: its address, authentication method, login and password or access token, and the selected network interface.

You can bind several Windows networks to one profile, such as home Wi-Fi and wired Ethernet. When the PC connects to one of them, RouterTray uses the credentials from the bound profile. Each network can be bound to only one profile.

<p align="center">
  <img src="docs/images/settings-profiles.png" width="924" alt="RouterTray settings showing Home, Office, and Lab router profiles">
</p>

## Quick start

### 1. Install RouterTray

Install RouterTray from [Microsoft Store](https://apps.microsoft.com/store/detail/9NXKRM5GTXD8).

Installers and portable versions are also available on the [Releases page](https://github.com/den67rus/routertray/releases). The x64 version is right for most PCs.

| Device | Installer asset | Portable asset |
| --- | --- | --- |
| Most Intel/AMD PCs | `RouterTray.App-win-x64-Setup.exe` | `RouterTray.App-win-x64-Portable.7z` |
| Windows on ARM | `RouterTray.App-win-arm64-Setup.exe` | `RouterTray.App-win-arm64-Portable.7z` |
| 32-bit Windows | `RouterTray.App-win-x86-Setup.exe` | `RouterTray.App-win-x86-Portable.7z` |

The installer sets up RouterTray for the current user. If the matching .NET 10 Desktop Runtime is missing, the installer offers to download and install it. This requires internet access and may prompt for administrator approval.

The portable and Microsoft Store versions include .NET. To run the portable version, extract the entire `.7z` archive and open `RouterTray.exe` in the top-level folder.

### 2. Prepare your router

First, create the policies you want to switch between in the Keenetic or Netcraze web interface. RouterTray works with existing policies and does not change their settings.

For login and password authentication, you can use the administrator account or create a separate user for RouterTray. Set a username and password, then enable only **Web interface** access. RouterTray does not need the other permissions.

<p align="center">
  <img src="docs/images/router-user-web-access.png" alt="Router user with Web interface access enabled" width="760">
</p>

On firmware 5.2 or later, you can create a token under **Management → Users and Access → Access Tokens**. Token sign-in requires an HTTPS URL with a trusted certificate.

For an existing profile, leave **Router address** blank and select **Access token**. RouterTray fills in the URL it finds and preserves any URL you enter manually.

If the router doesn't provide an HTTPS URL, select **Open “Domain Name”** and register a name. Wait for the certificate to be issued, return to RouterTray and select **Search again**. For local use, leave remote access to the web interface from the Internet disabled.

RouterTray mentions [KeenDNS](https://support.keenetic.com/skipper/kn-1912/en/15882-dns-service.html) or [CrazeDNS](https://support.netcraze.ru/extra/nc-1714/en/15882-dns-service.html) only when the router's panel clearly identifies the service. Otherwise, it directs you to **Domain Name** without naming a service. The router brand alone cannot identify the service.

If your router already has another HTTPS URL with a trusted certificate, you can enter it manually. Include the port if it differs from the default. If HTTPS is unavailable, choose **Login and password**.

### 3. Configure a profile

Start RouterTray. If there is no user settings file yet, the three-step setup wizard opens automatically.

1. **Welcome** looks for a router on the current network without sending credentials. It shows the local IP address and, when available, the model and connection type (Wi-Fi or Ethernet). If the router isn't found, select **Search again** or **Next** to enter the address yourself.
2. **Connection** lets you check the router address and choose a sign-in method on the same page. To use a different address, select **Edit**, enter the full URL and select **Done**. To switch back to automatic discovery, select **Find automatically**. The wizard suggests the router model as the profile name when available. Searching again preserves any name you enter. You can also link this profile to the current network for automatic selection.
   - **Access token** is selected by default. When the **Token** field becomes available, check that the HTTPS address belongs to your router. Select **Create token** to open the Access Tokens tab in the router’s web interface. Create and copy the token there, then return to RouterTray and select **Paste**. Changing the address clears the token.
   - **Login and password** uses your router’s web interface credentials. Select **Create user** to open the new account form in the router’s web interface. In automatic mode, RouterTray uses the current network’s gateway. HTTPS is optional for this method.
3. **Check and finish** checks whether the router recognizes your computer’s MAC address. If it doesn't, the wizard fills in the computer name from Windows. Keep it or enter a different name and select **Register**. This sets the name on the router only. The wizard then checks access policies automatically on the same screen.
   - If you see a private MAC address warning, you can turn off random hardware addresses for this Wi-Fi network, reconnect and select **Check again**. To keep the current address, acknowledge that the router may stop recognizing the computer if its address changes.
   - If no policies are available, select **Open web interface**, create policies and select **Check again**. If the policy request times out after registration, you can save the profile and check again later.
   - Select **Finish setup** to save the profile and move RouterTray to the Windows notification area.

To add another profile, right-click the **R** icon and select **Settings → Add profile**. Settings follow the Windows light or dark app theme.

- **Use the wizard** to find your router and check the connection.
- **Quick add** lets you enter a name, address and credentials even when the router is on another network. To use this profile on the current network, turn on network binding. Select **Add** to keep the profile or **Cancel** to discard just the draft.

Select **Save** to apply the changes. Selecting a profile for editing leaves the active tray profile unchanged.

<p align="center">
  <img src="docs/images/settings-quick-dark.png" width="924" alt="Quick add in the dark theme with an optional network binding">
</p>

### 4. Switch a policy

- **For this PC**, left-click the tray icon and select a policy.
- **For another device**, right-click the tray icon, open **All devices**, select a registered device and choose a policy.

Choose **Default** to remove the assignment and restore the router’s default policy for that device.

<p align="center">
  <img src="docs/images/quick-policy-switcher.png" width="180" alt="PC policy picker with Work VPN selected">
</p>

## How it works

RouterTray goes through a few steps when you switch a policy.

```mermaid
flowchart LR
    A["Click the tray icon"] --> B["Detect the current network"]
    B --> C["Select the router profile"]
    C --> D["Connect through the local API"]
    D --> E["Assign the policy to the selected MAC address"]
```

1. RouterTray checks which network the PC is connected to, such as your home Wi-Fi or a wired network.
2. It uses that network to select the linked router profile. The profile contains the router address, sign-in details, and network adapter to use.
3. RouterTray connects through the local API and loads the available policies.
4. The router assigns the policy to the MAC address of this PC’s selected network adapter or the device you chose in **All devices**. Other devices keep their policies.

If you use Ethernet, Wi-Fi, or virtual adapters at the same time, you can select the router profile and adapter manually.

## Compatibility

| Component | Support |
| --- | --- |
| Operating system | Windows |
| Architectures | x64, x86, ARM64 |
| Router | Keenetic or Netcraze with a local RCI API |
| Authentication | NDW2/NDW4 with a password or an access token over HTTPS on firmware 5.2 or later |

## Where settings are stored

- Settings are stored in `%LOCALAPPDATA%\RouterTray\appsettings.json`.
- Logs are stored in `%LOCALAPPDATA%\RouterTray\routertray.log`.
- Passwords and access tokens are protected with Windows DPAPI in the `CurrentUser` scope.
- RouterTray communicates with the router over your local network. The Velopack flavor checks this repository's GitHub Releases when enabled; the Microsoft Store flavor receives updates only through Store and does not make that check.
- The Velopack-installed version is located in `%LOCALAPPDATA%\RouterTray.App`; user settings remain in `%LOCALAPPDATA%\RouterTray` and are not replaced by updates.

## Troubleshooting

<details>
<summary><strong>The tray icon is missing</strong></summary>

Open the Windows notification-area overflow menu and look for the blue **R** icon. RouterTray can run only one instance. If it is already running, opening it again will not show another window, so it may look like nothing happened.

</details>

<details>
<summary><strong>No policies are listed</strong></summary>

Check that the policies have been created on the router and are available to the selected account. Then right-click the tray icon and open **PC policy**. RouterTray will refresh the list.

</details>

<details>
<summary><strong>No profile matches the current network</strong></summary>

Open **Settings**, choose a profile, and select **Bind current network**. You can also disable automatic selection and choose the profile manually from the tray menu.

</details>

<details>
<summary><strong>The wrong network adapter is being managed</strong></summary>

Open **Interface** from the tray menu and select the adapter connected to the router. It determines the gateway address and the MAC address whose policy will be changed.

</details>

<details>
<summary><strong>The router is unreachable or authentication fails</strong></summary>

For password sign-in, check your username and password. If the router is the gateway for the current network, you can leave its URL empty.

When RouterTray selects a linked profile automatically, the gateway must belong to one of its linked networks. If the selected adapter is on a different network, switch the interface back to automatic selection. If your browser redirects to a different hostname during sign-in, verify the final router address and enter it in the profile. Changing the address in Settings clears the token.

For token sign-in, check the **Router address** field. If discovery could not verify the address, open `http://my.keenetic.net/` or `http://my.netcraze.net/` on the router's network. After the redirect, check that the web interface opens over HTTPS without certificate warnings. Enter the final HTTPS URL in RouterTray. A `403` response with `0x2310, secure connection required` means the router requires a secure connection. RouterTray does not forward tokens across redirects.

Error details are written to `%LOCALAPPDATA%\RouterTray\routertray.log`.

</details>

## Build from source

[![Build status](https://github.com/den67rus/routertray/actions/workflows/release.yml/badge.svg)](https://github.com/den67rus/routertray/actions/workflows/release.yml)

Building requires Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

The right-click menu, setup wizard, Settings, and About use WinUI 3 through XAML Islands. WinForms manages the windows and tray icon. Each build includes the Windows App SDK libraries for the selected architecture, so copy the entire publish directory when moving the application.

The application project, source code, resources, default settings, and publish profiles live in `src/RouterTray`. Tests live in `tests/RouterTray.Tests`, developer tools in `tools`, and packaging scripts in `packaging`. Open `RouterTray.slnx` at the repository root to work with all projects.

```powershell
git clone https://github.com/den67rus/routertray.git
cd routertray

dotnet restore RouterTray.slnx
dotnet build RouterTray.slnx -c Release --no-restore -warnaserror
dotnet test RouterTray.slnx -c Release --no-build --no-restore
dotnet run --project tools/StoreScreenshotStudio -c Release --no-build --no-restore -- --smoke
dotnet test tests/RouterTray.Tests -c Release -p:StoreBuild=true
dotnet run --project tools/StoreScreenshotStudio -c Release -p:StoreBuild=true -- --smoke
```

The `--smoke` command loads hidden WinUI windows and both tray menus with test profiles. Network client tests use stubs and a loopback HTTP server. Before release, verify sign-in and policy changes on a test router.

Choose the target platform for the build: `win-x64`, `win-arm64`, or `win-x86`.

```powershell
dotnet publish src/RouterTray/RouterTray.csproj -c Release -r win-x64 --self-contained true -o artifacts/publish/win-x64
```

For GitHub releases, run `dotnet tool restore` to install the Velopack CLI. The packaging script uses 7-Zip for portable archives. The original channels (e.g. `win-x64`) keep updates self-contained for portable copies and existing installations. New installers use separate channels (e.g. `win-x64-installed`) and share the system .NET runtime.

The [privacy policy](PRIVACY.md) is available in English.

## Contributing

Found a bug or want to suggest an improvement? Create an [Issue](https://github.com/den67rus/routertray/issues). Small pull requests are welcome too.

## License

RouterTray is available under the [MIT License](LICENSE).
