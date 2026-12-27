# Shibati lantern court

[Current declarative recipe](../../models/cn-cq-shibati-lantern-court.json) · [API contract](../../TRANSLATION.md) · [Regional preview](https://kds5601.github.io/earth/#shibati)

An exterior study of the public pedestrian area in Chongqing, China. The contributor authorized publication of the model. The estimated WGS84 anchor identifies the public site. The public model contains only the local capture day and order. No source photographs, filenames, exact capture times, camera coordinates, people or interiors are included. The [district reference](https://gochina.com.tw/chongqing-shibati/) helps identify the place. Its media are not part of this model.

The area is approximately 45 × 45 metres. Scale, alignment, elevations, sign lettering, vegetation, stalls, hidden sides, spacing and connection between the cliff and court are estimates. The three abstract view labels describe the downhill view, gallery and close sign view. Regions locate visible features and do not quantify measurement accuracy. The analytical model reproduces the shape of 120 lantern bodies. The three surface patterns are synthetic. Model code is distributed under the [project license](../../LICENSE).

## Use the published model

Run these commands at the repository root after building the C# translator. These paths do not require Blender or a font. The preview and mesh are local build products.

```sh
dotnet out/Earth.dll build cn-cq-shibati-lantern-court
dotnet out/Earth.dll preview models/cn-cq-shibati-lantern-court.json out/shibati.png
```

## Reproduce the initial authoring pass

The files here are trusted development tools, separate from API input. Inspect them before running. Run in this directory with .NET 11, Blender 5.3 and a local Chinese font. Set `SHIBATI_FONT` to a font you can use or use the Windows fallback. No font file is distributed. A different font can change text outlines, so use the published JSON for consistent geometry.

```sh
dotnet run --project Shibati.csproj -c Release
blender --background --factory-startup --disable-autoexec --python-exit-code 1 --python assemble.py -- export only
dotnet run --project master/Upgrade.csproj -c Release -- shibati-model.json rebuilt.json
```

The C# layout drives the local assembly pass. The upgrade checks the original shell vertices before replacing them with analytic parameters. Keep later observation revisions in the model JSON. Re-running the initial authoring pass does not replay later edits.
