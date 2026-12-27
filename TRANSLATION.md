# Earth model translation v1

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
| `planet` | `segments` | WGS84 globe, 360, 1080 or 2160 longitude segments |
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

Send the request body as `application/json`. The service accepts at most 1 MiB per JSON request, 32 nesting levels and unique keys. It processes one mesh at a time. Examples for a second terminal in the repository root follow. Use `curl.exe` on Windows.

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

Failures return `application/problem+json`. Expect 400 for malformed JSON or a missing/invalid output format, 413 for oversized bodies, 415 for unsupported media and 422 for invalid recipes or geometry. For example, `{"status":422,"code":"invalid_recipe","pointer":"/parts/0/size"}` identifies the first box's dimensions. An empty pointer refers to the entire request. Treat descriptions as explanatory text.

For a file-based workflow, the same checks are available without HTTP. The translator creates a new output file and refuses to overwrite an existing one.

```sh
dotnet out/Earth.dll validate examples/road.json
dotnet out/Earth.dll translate examples/road.json road.glb
```
