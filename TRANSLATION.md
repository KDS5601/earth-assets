# Earth model translation v1.3

[한국어](TRANSLATION.ko.md) · [OpenAPI 3.1](translate.openapi.json) · [Input schema](model.schema.json) · [Building](examples/building.json) · [Road](examples/road.json)

An AI interprets authorized evidence and writes **one JSON object describing geometry**. A consumer runs the translator beside their production tool. Checking or translating the object does not add it to the catalog or change Git. The public explorer only displays previews.

## Contract for an AI author

1. Look up an existing object by ID or location. Read the schema from the same Git revision. A revision of a real model keeps its ID and increments its positive integer `version`. This field is independent of the API major version.
2. Establish scale from a known measurement. Ask for missing dimensions when the evidence is insufficient. Record estimates and unknowns in `source` and the review notes. Do not infer home interiors. Confirm shared-space permissions before contribution.
3. Emit the object itself as UTF-8 JSON. Exclude photos, private locations of cameras, secrets, scripts, prose outside JSON and Markdown fences. Use `sourceUrl` for a public evidence reference. The translator never retrieves it. A scope label or a successful validation does not establish rights or verify measurements.
4. Submit the same object to both operations. On failure, inspect `code` and `pointer`, correct the object, then validate again. Save the translation as a local file. To contribute a model, use a separate Git pull request following [AGENTS.md](AGENTS.md).

## Coordinate and shape conventions

Common fields are `id`, `version`, `title`, `kind`, `unit` (always `m`), `source`, `sourceUrl` and `license`. The optional English title is `title_en`. Keys are case-sensitive. Extra keys and nulls are rejected.

| Kind | Additional fields | Meaning |
|---|---|---|
| `planet` | `segments` | WGS84 globe, 360, 1080 or 2160 longitude segments, default 2160 |
| `terrain` | `lat`, `lon`, `km` | Square centred on the anchor. Only the side length uses kilometres. |
| `building` | `lat`, `lon`, `scope`, `parts` | `exterior` or permitted `shared` spaces. Boxes use centre and full size before rotation. Positive yaw turns east toward north in degrees around each box centre. |
| `road` | `lat`, `lon`, `width`, `points` | Total width and ordered centreline in metres. Adjacent horizontal positions must differ by at least 1 mm. Split sharp reversals. |

Anchors use WGS84 latitude and longitude in degrees. For buildings and roads, define the base plane at the local origin. Use local coordinates in **east, north, up** order. A box with centre `[0,0,4]` and size `[10,12,8]` rests on that plane. Regional terrain uses the elevation convention in [the grid notes](grids/README.md).

Both exports and validation bounds use metres and a right-handed Y-up frame. For local models, input `[E,N,U]` becomes `[E,U,-N]`. For the planet, ECEF `[X,Y,Z]` becomes `[X,Z,-Y]`. Measure in world space after import. Preserve the recipe alongside the output for source, licensing, and placement.

## Reference implementation

The [read API](openapi.json) works on GitHub Raw. **POST operations only run on the consumer's machine.** The supplied server binds to the loopback interface. A remote AI needs a tool running there or its own checked-out copy. No model upload, account, or cloud service is required.

```sh
dotnet build src/Earth.csproj -c Release -o out
dotnet out/Earth.dll test-api
dotnet out/Earth.dll serve
```

Send the request body as `application/json`. The default service accepts at most 128 MiB per validation or translation request, 32 nesting levels and unique keys. It processes one mesh at a time. Examples for a second terminal in the repository root follow. Use `curl.exe` on Windows.

```sh
curl --fail-with-body -H "Content-Type: application/json" --data-binary "@examples/building.json" http://127.0.0.1:5192/v1/validate
curl --fail -H "Content-Type: application/json" --data-binary "@examples/building.json" "http://127.0.0.1:5192/v1/translate?format=glb" -o building.glb
curl --fail -H "Content-Type: application/json" --data-binary "@examples/building.json" "http://127.0.0.1:5192/v1/translate?format=obj" -o building.obj
```

| POST | Success |
|---|---|
| `/v1/validate` | 200 JSON with frame, bounding box and mesh counts. The building example yields 24 vertices, 12 triangles and bounds `[-5,0,-6]` to `[5,8,6]`. |
| `/v1/translate?format=glb` | 200 `model/gltf-binary` with normals, vertex colors and model metadata |
| `/v1/translate?format=obj` | 200 `model/obj`, UTF-8 positions and one-based triangle indices. Geometry only. |

Failures return `application/problem+json`. Expect 400 for malformed JSON or a missing/invalid output format, 413 for oversized bodies, 409 for refinement conflicts, 415 for unsupported media and 422 for invalid recipes or geometry. For example, `{"status":422,"code":"invalid_recipe","pointer":"/parts/0/size"}` identifies the first box's dimensions. An empty pointer refers to the entire request. Treat descriptions as explanatory text.

For a file-based workflow, the same checks are available without HTTP. The translator creates a new output file and refuses to overwrite an existing one.

```sh
dotnet out/Earth.dll validate examples/road.json
dotnet out/Earth.dll translate examples/road.json road.glb
```

## Native global relief

Submit the [tile example](examples/world-tile.json) to validation or translation. For `planet` use either `segments` for an overview or `tile` for native detail. Tile coordinates are [column, row] from the northwest corner at 180°W, 90°N. Each area spans 15 degrees. Columns 0–23 increase eastward and rows 0–11 southward. The command `dotnet out/Earth.dll world-tile 19 4` builds the patch containing Chongqing.

All 233,280,000 NOAA one-arc-minute samples are represented across the 288 tiles. North–south spacing is about 1.85 km. East–west spacing depends on latitude. ECEF export uses the global axis convention, including shared edge vertices. Local architecture needs separate evidence.

## Full detail and lightweight previews

Source geometry remains at full detail through `/v1/translate`. See [the compact example](examples/detail.json). For rounded features, use a keyed part with `ellipsoids`. Each row contains local east, north, up offsets followed by the three radii in metres. Radii are in (0, 16]. The generator samples principal circles to a maximum chord deviation of 0.1 mm before float export. This is a tessellation setting. Real dimensions still need independent evidence. Prefer small local frames when modelling fine details.

For a box or explicit surface, `finish` can be `brick`, `timber` or `stone`. The GLB includes one shared 8192 × 8192 grayscale PNG per selected finish. Generated planar UVs repeat every 4.096 m. Split vertices on hard edges. The pattern modulates the part color. These synthetic materials are estimates. OBJ exports geometry only. Preserve the JSON as the editable source.

`POST /v1/preview` accepts the same JSON and returns a 1280 × 896 RGB PNG rendered offline with vertex colors. No original images, embedded model or material maps are copied into the preview. The CLI accepts a PNG path or `-` to write only the PNG to stdout. Publish only reviewed static images to the explorer.

```sh
dotnet out/Earth.dll preview examples/detail.json review.png
dotnet out/Earth.dll translate examples/detail.json source.glb
curl --fail -H "Content-Type: application/json" --data-binary "@examples/detail.json" http://127.0.0.1:5192/v1/preview -o card.png
```

All four POST endpoints require uncompressed UTF-8 JSON. Image types and multipart uploads receive 415, malformed JSON receives 400, unknown fields and recognized inline image encodings receive 422. Metadata fields have length limits. The service never resolves URLs or stores request bodies. Keep checking source rights, text, identifiers and privacy before publication.

## Refine a photographed feature

The [synthetic refinement example](examples/refine.json) replaces a gable and adds a sill. POST the current recipe in `model`, its expected `modelId` and `baseVersion`, and at least one of `updates` (complete replacement parts) or `additions` (new parts) to `/v1/refine`. The result is a complete, validated recipe at the next revision. Read the latest source before editing and save the response separately. The service is stateless and checks the submitted base only. Publishing requires separate review.

- Assign unique, stable `key` values. Split visible panels, signs and inferred backs into separate parts. Existing anonymous boxes still translate. Give them keys in a new baseline before updating them by key.
- Use exactly one of `size` for boxes, `surface` for explicit triangles, or `ellipsoids` for curved parts. Supply flat, metre-valued east/north/up offsets from `center` in `vertices` and zero-based, counterclockwise triangle triples in `indices`. Split hard edges and use every vertex. The generator applies `yaw` before translation. Optional sRGB `color` uses `#RRGGBB` in GLB.
- Set `detail` to 0 for inferred, 1 for observed outlines or 2 for detailed visible features. This describes the representation. Document measurement uncertainty separately. Levels 1 and 2 require `evidence`. Each entry uses a stable anonymous `view` token and a normalized `rect` in upright image coordinates, ordered left, top, right, bottom from the top left. Use up to 128 distinct views per part. Optional `imageSize` is the original upright width and height in pixels, consistent across references to one view.
- A feature covering 10% of a 4,000-pixel width has about 400 source pixels. Focus geometry on readable edges and details. Allow for blur, perspective and occlusions. Keep hidden geometry inferred. Check scale with a known length and independent viewpoints. Crops of one photo share one view token.
- Supply a new view or increase detail. Previous evidence, omitted color and untouched parts are retained. A stale version, conflicting region, repeated evidence alone, or reducing the detail level or triangle count of an observed surface returns 409. Inspect the actual shape and source evidence separately. Triangle counts alone cannot establish quality.
- The optional validation summary `observations` counts inferred, outline and detailed parts and distinct views. `multiView` counts parts referenced by at least two photos. The count makes no claim about camera separation or accuracy.

```sh
curl --fail-with-body -H "Content-Type: application/json" --data-binary "@examples/refine.json" http://127.0.0.1:5192/v1/refine -o next.json
dotnet out/Earth.dll validate next.json
dotnet out/Earth.dll translate next.json next.glb
```

The equivalent CLI is `dotnet out/Earth.dll refine examples/refine.json next.json`. To keep a large model separate, use `dotnet out/Earth.dll refine current.json changes.json next.json` and omit `model` from the change file. Use a fresh output path.

The default model limit is 128 MiB. Older launchers can keep the optional `--large` flag. Refinement requests can contain twice the model limit plus 64 KiB. The result must fit the configured model limit. Split larger areas into separate models beyond 8,192 parts or 4,000,000 vertices or triangles including generated geometry per model.
