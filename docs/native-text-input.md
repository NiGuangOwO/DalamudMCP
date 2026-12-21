# Native text input

`set_addon_text_input` replaces a native `TextInput` value via the SDK's `AtkComponentTextInput.SetText`. It is mutation-gated (including `dryRun`). It does not synthesize keys, press Enter, submit chat, trigger search buttons, or build callback payloads, though native input listeners may still react to the edit.

## Usage

Discover the loaded addon and `componentType="TextInput"` through MCP, then pass `nodeId` and `componentPath` (omitted/empty means top-level only). Run `dryRun=true` first. Optional `expectedText` and `expectedAddonId` guards reject stale state. Rediscover node and addon IDs after replacement; the addon ID alone is not a lifetime token.

- Input `text` must be single-line plain Unicode, at most 256 UTF-8 bytes; empty clears the field.
- NUL, control characters, Unicode line/paragraph separators, malformed surrogates, and oversized strings are rejected.
- Identical text performs no native edit.
- Inspect returned `text` and `exactMatch`; native length and sanitization rules still apply.

## Execution and verification

On the framework thread, the tool checks exact addon name, readiness, visibility, component discriminator, owner node, and owning addon. Scoped ULD arrays reject duplicate IDs. Hidden, cyclic, or unreadable ancestry and disabled controls are refused. The target SDK function must resolve to executable memory before editing.

After editing, identities are re-resolved; if replaced, the call returns `verified=false` rather than reading a stale control. No hook, subscription, or held input remains. In `dryRun`, `text` is the current value, so `exactMatch=false` simply indicates the edit would change it.

Use explicit observed UI actions for submission; `verified=true` only confirms the field text readback.

## Tests

```powershell
dotnet build src/DalamudMCP/DalamudMCP.csproj -c Debug
dotnet build src/DalamudMCP/DalamudMCP.csproj -c Release
dotnet run --project tests/NativeUiReadTest/NativeUiReadTest.csproj
dotnet run --project tests/PluginLoadTest/PluginLoadTest.csproj
dotnet run --project tests/ProtocolSmokeTest/ProtocolSmokeTest.csproj
```
