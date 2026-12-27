# Numerical elevation inputs

NOAA National Centers for Environmental Information. 2022. [ETOPO 2022 15 Arc-Second Global Relief Model](https://doi.org/10.25921/fd45-gt74). Accessed 2026-12-27 using the aggregated [60 arc-second Ice Surface grid](https://oceanwatch.pifsc.noaa.gov/erddap/griddap/ETOPO_2022_v1_60s.html). Original data may be used and redistributed for free under the source terms. Not for legal use. No warranty of accuracy.

- World grid from `z[2:5:10799][2:5:21599]`. Average the four adjacent samples on each 10 arc-minute grid intersection. Rows begin at 90°N, columns at 180°W. The longitude seam wraps. Each pole has a single average. 2160 × 1081 values in bands of up to 136 rows.
- Korea inset from `z[7260:1:7859][7380:1:7979]`. 600 × 600 sample centers in 31–41°N, 123–133°E at 1 arc-minute spacing. Two bands of 300 rows. The generator blends the boundary over 0.25 degrees.
- Each numbered binary is a gzip stream of signed little-endian 16-bit row deltas in integer metres. Start at zero for each row and add the deltas west to east, progressing north to south. Data grid spacing differs from mesh spacing. Revision 2 of the globe uses the full 10-minute world grid. The previous revision sampled every 20 minutes.

## Native global tiles

The [NOAA ETOPO 2022 ice surface GeoTIFF](https://www.ngdc.noaa.gov/mgg/global/relief/ETOPO2022/data/60s/60s_surface_elev_gtif/ETOPO_2022_v1_60s_N90W180_surface.tif) is the source of the `relief60` dataset. See [NOAA NCEI](https://www.ncei.noaa.gov/products/etopo-global-relief-model) and [the dataset DOI](https://doi.org/10.25921/fd45-gt74). The 21,600 × 10,800 floating-point samples were rounded to integer metres. File names are zero-based column-row pairs. Each file contains 900 × 900 row-delta values in the same format as the overview, with sample centres starting at 179°59′30″W and 89°59′30″N.

For offline reproduction, run `dotnet /path/to/Earth.dll import-world /path/to/ETOPO_2022_v1_60s_N90W180_surface.tif` in an empty working directory. The importer checks the pinned SHA-256 and produces `grids/relief60`. The original GeoTIFF is unnecessary for normal builds. The tile meshes use each original cell centre and share the next tile's first column and row, including longitude wrap. At each pole a single extra vertex closes the fan. Only the overview uses the coarser source grid.
