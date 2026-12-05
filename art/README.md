# Original Super Geotuner art

The original AI-assisted source sheet is `sources/station_sheet.png`. It contains the steel and copper station body and separate indicator and reflection sprites. `assets.json` records its exact SHA-256, the authoring code hashes, the compiled runtime hashes, and the measured station animation dimensions.

The source retains the whole illustration. The build process extracts the four sprites with padding, fits the body uniformly to the station's floor and horizontal mounting area, then authors the indicator transitions separately. The build-menu icon uses a 192-pixel rendition of the same original silhouette in frame zero of the `ui` symbol. The eight clips run at 30 fps. The 64, 150, and 62 work frames match the game's existing Duplicant motions.

## Rebuild and verify

From the repository root, use Python 3.10 or later, Pillow, and kanimal-SE 1.3.31. The optional command-line paths override the tooling retained by the sibling original-art project.

```powershell
python -X utf8 art/build_station.py build --converter 'D:\Tools\kanimal-cli.exe'
python -X utf8 art/build_station.py verify
```

Verification requires only standard-library Python. It reads the authored PNG and binaries, checks atlas references, motion, exact frame rates, clip lengths, culling bounds, and the recorded hashes. Build writes editable SCML, extracted sprites, and a fixed 64 px/cell preview to `art/build/`. Only the final PNG, ANIM, and BILD files in `anim/assets/oni_super_geotuner/` go into the mod package.

Record authoring hashes from the LF-normalized Python files specified by `art/.gitattributes`. Validate a fresh Git export before shipping a package.

The station uses an independently drawn silhouette and original motion. The worker animation remains a game reference. Confirm the hand contact, visual state transitions, and mounting alignment in the game before treating the model as live-verified.
