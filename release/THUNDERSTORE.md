# Thunderstore upload (v2.0.0)

1. Build: `dotnet build TheFloorIsLava/TheFloorIsLava.csproj -c Release`
2. Copy into staging:
   ```
   release/thunderstore-staging/plugins/TheFloorIsLava.dll
   release/thunderstore-staging/config/com.thefloorislava.whiteknuckle.cfg
   ```
3. Zip the contents of `release/thunderstore-staging/` (not the folder itself):
   - `manifest.json`
   - `icon.png`
   - `README.md`
   - `plugins/TheFloorIsLava.dll`
   - `plugins/TheFloorIsLava/Textures/01_seamless_magma.png`
   - `config/com.thefloorislava.whiteknuckle.cfg`
4. Push the repository first: the README loads its screenshots and GIF from `docs/media` on GitHub.
5. Upload to [White Knuckle Thunderstore](https://thunderstore.io/c/white-knuckle/).

**Dependency:** `BepInEx-BepInExPack-5.4.2305` (BepInEx 5.4.23.5)

When bumping versions, update `manifest.json`, `VERSION.txt`, `TheFloorIsLava/Plugin.cs`, and `CHANGELOG.md` together.
