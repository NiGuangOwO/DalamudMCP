# DalamudMCP logo

A cyan crystal (game client), three connection terminals forming an M-shaped bridge frame, and a crimson lunar arc on a midnight background—text-free for plugin-list legibility.

- `assets/branding/logo-master.png`: original 1254×1254 master artwork (keep for future exports).
- `src/DalamudMCP/images/icon.png`: 512×512 PNG for plugin use and manifest `IconUrl`.
- Debug/Release builds copy `images/icon.png` beside the DLL for local dev installs (keep the `images` directory when moving a dev build). DalamudPackager emits `images/icon.png` beside the Release `latest.zip` as a sidecar.
- The settings header loads the embedded `DalamudMCP.icon.png` resource asynchronously via Dalamud's shared texture provider; per-frame wraps are managed by Dalamud and not disposed by the plugin.

Artwork was generated with OpenAI image generation and resized mechanically. Dalamud's [PluginImageCache.cs](https://github.com/goatcorp/Dalamud/blob/master/Dalamud/Interface/Internal/Windows/PluginImageCache.cs) expects square icons ≤ 512×512 and discovers local dev icons at `images/icon.png`.
