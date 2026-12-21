# VaultKeeper for Chrome and Edge

Only `manifest.json` and the icon live here. The scripts are shared with the Firefox add-on and are copied in
from `FirefoxExtension\` when VaultKeeper is built (see `VaultKeeper.csproj`), so the built app has a complete
`ChromeExtension` folder next to `VaultKeeper.exe`.

The `key` in the manifest fixes the extension ID to `fdblnglfcnaigjmdldfdmkeikcofhdik`, which VaultKeeper allows
to connect. To load it: open `chrome://extensions` (or `edge://extensions`), turn on Developer mode, click
**Load unpacked** and pick the `ChromeExtension` folder shown in VaultKeeper under ⋯ → Chrome and Edge auto-login.
