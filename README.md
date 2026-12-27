# Earth Assets

**English** · [한국어](README.ko.md)

[Earth](https://github.com/KDS5601/earth) publishes editable terrain meshes here. The [explorer](https://kds5601.github.io/earth/) shows previews only. This repository tracks the [catalog](catalog.json), while [release v1](https://github.com/KDS5601/earth-assets/releases/tag/v1) holds the GLB files.

| Model | Extent | Frame |
|---|---|---|
| [Earth](https://github.com/KDS5601/earth-assets/releases/download/v1/earth-wgs84.glb) | Full planet, 582,122 vertices | Earth center, glTF X/Y/Z = ECEF X/Z/−Y |
| [Seoul](https://github.com/KDS5601/earth-assets/releases/download/v1/seoul-terrain.glb) | 100 × 100 km | 37.5665° N, 126.9780° E |
| [Hallasan](https://github.com/KDS5601/earth-assets/releases/download/v1/halla-terrain.glb) | 50 × 50 km | 33.3617° N, 126.5292° E |

## For tools and GPTs

Read the [machine-readable JSON](https://raw.githubusercontent.com/KDS5601/earth-assets/main/catalog.json). Match `id`, `kind`, `version` or the geographic center and side length. Read each item's `license`, follow its `url` and verify `bytes` and `sha256` before import. The `file` field is a path relative to a local asset store. Tools need network and binary file access. Only terrain and the planet are available in v1.

One unit equals one metre. Regional GLBs use a local azimuthal equidistant frame with X east, Y elevation, Z south. The center defines the horizontal origin. Heights include the seafloor and use EGM2008 values with the zero surface approximated by WGS84. Relief has no vertical exaggeration. Vertex colors show elevation. These coarse meshes are for creative work and are unsuitable for surveying or legal use.

## Source and terms

Derived from NOAA National Centers for Environmental Information, 2022, [ETOPO 2022](https://doi.org/10.25921/fd45-gt74), via the [60 arc-second Ice Surface dataset](https://oceanwatch.pifsc.noaa.gov/erddap/griddap/ETOPO_2022_v1_60s.html), accessed December 27, 2026. Credit NOAA when reusing these models. The source data have their own reuse terms. The [project license](https://github.com/KDS5601/earth/blob/main/LICENSE) covers original project code and documentation.
