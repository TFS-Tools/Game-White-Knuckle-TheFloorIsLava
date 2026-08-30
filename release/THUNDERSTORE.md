# Thunderstore upload (v1.29.13)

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
   - `config/com.thefloorislava.whiteknuckle.cfg`
4. Upload to [White Knuckle Thunderstore](https://thunderstore.io/c/white-knuckle/).

**Dependency:** `BepInEx-BepInExPack-5.4.2305` (BepInEx 5.4.23.5)

When bumping versions, update `manifest.json`, `VERSION.txt`, `TheFloorIsLava/Plugin.cs`, and `CHANGELOG.md` together.
