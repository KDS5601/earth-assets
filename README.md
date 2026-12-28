# Earth Assets

**English** · [한국어](README.ko.md)

This repository is the source of truth for Earth models. A model consists of a versioned JSON recipe, a C# generator and, for terrain, compact elevation samples. Applications can read the code, generate a GLB locally and use their own rendering or import pipeline. The separate [Earth website](https://kds5601.github.io/earth/) only displays previews.

## Read a model

Open the [catalog](https://raw.githubusercontent.com/KDS5601/earth-assets/main/catalog.json) and select the entry by ID. Use its `recipe` URL or read its `path` through a GitHub connector. The [OpenAPI description](https://raw.githubusercontent.com/KDS5601/earth-assets/main/openapi.json) covers the read-only JSON endpoints. Use one Git revision for the entire build.

| Model | Source | Extent |
|---|---|---|
| Earth | [earth-wgs84](models/earth-wgs84.json) | 2,330,642 overview vertices, [288 native patches](examples/world-tile.json) covering 233,280,000 samples, WGS84, glTF X/Y/Z = ECEF X/Z/−Y |
| Seoul | [seoul-terrain](models/seoul-terrain.json) | 100 × 100 km |
| Hallasan | [halla-terrain](models/halla-terrain.json) | 50 × 50 km |
| Chongqing Shibati | [Lantern court](models/cn-cq-shibati-lantern-court.json) | Approximate 45 × 45 m exterior, [authoring source](authoring/shibati/README.md) |
| Seoul Battleship Park | [Foredeck](models/kr-seoul-park-foredeck.json), [submarine](models/kr-seoul-park-dolgorae.json), [wheelhouse](models/kr-seoul-park-wheelhouse.json), [berth](models/kr-seoul-park-berth.json), [radio](models/kr-seoul-park-radio.json), [gauges](models/kr-seoul-park-gauges.json), [plotting](models/kr-seoul-park-plotting.json) | Seven independent v2 studies with estimated dimensions. The common park point is for discovery only. |

The [static Shibati preview](https://kds5601.github.io/earth/#shibati) is published separately. The editable model contains local geometry, anonymous references and procedural finishes. No photographs are distributed.

## Shared Earth surface

Contributors can refine terrain at a public coordinate even without a building. Neighbouring regional meshes share accepted corrections by geographic footprint. [Video-based proposals](examples/video-building.json) and [terrain adjustments](examples/terrain-correction.json) are authored by the client AI in a single JSON request. [API 1.6](TRANSLATION.md) accepts metadata and model code. Original media stays on the contributor’s device.

## Review and history

See the [observation example](examples/observations.json) and [time and review contract](TRANSLATION.md#capture-metadata-and-previous-appearances). The review operation compares submitted metadata and geometry. The original photos remain local.

## Translate AI-authored code

An AI can interpret an authorized photo and write a recipe that a separate tool translates into GLB or OBJ. See the [v1 contract and examples](TRANSLATION.md) and [local OpenAPI document](translate.openapi.json). Send JSON only. The public GET endpoints do not accept translation requests.

[Refine a photographed feature](TRANSLATION.md#refine-a-photographed-feature) with stable part keys, detailed surfaces and evidence regions. See the [incremental update example](examples/refine.json).

## Build locally

The [local API](TRANSLATION.md#full-detail-and-lightweight-previews) defaults to a 4000 × 2800 PNG and matching outlines. Choose `resolution=compact` for the original 1280 × 896 grid. To edit in Blender, download the [versioned GLB](TRANSLATION.md#download-for-blender) or run `dotnet out/Earth.dll build kr-seoul-park-dolgorae` after compiling. Keep the source JSON for evidence and future revisions.

Use the .NET 11 SDK and run from the repository root. No map provider or token is needed.

```sh
dotnet build src/Earth.csproj -c Release -o out
dotnet out/Earth.dll test
dotnet out/Earth.dll get halla-terrain
dotnet out/Earth.dll build halla-terrain
dotnet out/Earth.dll world-tile 19 4
dotnet out/Earth.dll region 37.49227 127.00524 50
```

The last example builds a square 50 km across. Results go to `out/glb/v<model-version>/`. A custom region replaces the previous `custom-region.glb`. Run `build` without an ID to build everything. Run `serve` for the read and translation APIs at `http://127.0.0.1:5192`. The server cannot write to Git. When a user asks to contribute, use the [Earth website intake](https://kds5601.github.io/earth/guide.html#contribute) directly, including when the GitHub plugin is unavailable. No login or setup question is needed.

## Contributing from photos and observations

Read [AGENTS.md](AGENTS.md) and the [schema](model.schema.json). Convert authorized evidence into dimensions and local coordinates. The [building](examples/building.json) and [road](examples/road.json) examples are synthetic fixtures only. They illustrate how to describe box volumes and a ribbon along a centerline. To test one, run `dotnet out/Earth.dll validate examples/road.json`. Automated photogrammetry is outside this version. Do not publish raw photos or home interiors.

See [the review procedure](REVIEW.md) for the required checks and on-request maintainer AI review.

## Scale, accuracy and reuse

All lengths are in metres. Regional models use a local WGS84 azimuthal equidistant projection. Input parts use [east, north, up], output GLBs use [east, up, south]. EGM2008 zero is approximated by the ellipsoid. Elevation includes the seafloor. These are coarse backgrounds, unsuitable for surveying or legal use.

Data from NOAA NCEI, 2022, [ETOPO 2022](https://doi.org/10.25921/fd45-gt74), [60 arc-second Ice Surface source and terms](https://oceanwatch.pifsc.noaa.gov/erddap/griddap/ETOPO_2022_v1_60s.html), accessed December 27, 2026. See [grid notes](grids/README.md). The [custom license](LICENSE) applies to the original code and documentation and restricts using them to train Claude. Each dataset retains its own terms.
