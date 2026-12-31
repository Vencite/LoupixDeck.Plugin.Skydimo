# Development

This repository builds the Skydimo plugin.

## Requirements

- .NET 10 SDK in WSL or Linux
- LoupixDeck with a compatible Plugin SDK for runtime checks

## Build and smoke check

    dotnet restore
    dotnet build -c Release --no-restore
    dotnet run --project tests/SkydimoSmoke/SkydimoSmoke.csproj -c Release
    git diff --check

The host provides LoupixDeck.PluginSdk.dll. Keep the package reference compile-only with ExcludeAssets=runtime.

On Windows, `SkydimoSmoke.exe --live` also tests the real lights for about 15 seconds and restores them.

## Local installation

Run scripts/deploy-dev.sh from WSL. It builds the plugin and copies its output into the current Windows user's LoupixDeck plugin directory. If LoupixDeck is running, the script quits it after a successful build and starts it again when the files are copied.

## Compatibility

Treat plugin.json id, assembly name, command IDs, command parameter order and meaning, and settings keys as public compatibility surface. Preserve them across releases or provide a migration plan. Keep plugin.json sdkVersion aligned with PluginMetadata.SdkVersion and the SDK package. Use SdkInfo.Version when supported.

## Release

The release workflow calls the reusable workflow in RadiatorTwo/LoupixDeck.PluginSdk. A manual workflow_dispatch run packages an artifact without publishing. A published GitHub Release uses the tag v<plugin.json version>. The package must not include LoupixDeck.PluginSdk.dll.

## Sources

Before changing SDK usage, inspect the current plugin, relevant plugins under Vencite/LoupixDeck.Plugin.*, RadiatorTwo/LoupixDeck, RadiatorTwo/LoupixDeck.PluginSdk, then official LoupixDeck documentation/issues/PRs. Check project, manifest, command and rendering contracts against upstream source.
