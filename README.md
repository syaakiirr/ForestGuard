# ForestGuard

Sistem permit dan pemantauan pembalakan untuk negeri Pahang. Syarikat memohon permit dengan melukis kawasan cadangan, dan pegawai menyemak serta meluluskannya. Imej Sentinel-2 dibandingkan setiap kitaran untuk mengesan kehilangan litupan hutan. Setiap perubahan disemak terhadap permit yang sah pada masa itu dan lapisan hutan rasmi. Perubahan di luar permit menjadi **amaran untuk disemak pegawai**, bukan penemuan kesalahan.

Reka bentuk penuh: [FORESTGUARD_SYSTEM_ARCHITECTURE.md](FORESTGUARD_SYSTEM_ARCHITECTURE.md). Keputusan pilot data: [docs/PHASE0_REPORT.md](docs/PHASE0_REPORT.md).

## Komponen

| Folder | Teknologi | Peranan |
|---|---|---|
| `api/` | ASP.NET Core 8, EF Core, PostGIS, NetTopologySuite | Aliran permit, RBAC (JWT), padanan ruang permit, amaran, siasatan, jejak audit tambah-sahaja, giliran job |
| `worker/` | Python 3.12, pystac-client, odc-stac, rasterio | Cari imej Sentinel-2 L2A, komposit median bertopeng awan, peraturan kehilangan hutan, bukti PNG/GeoTIFF |
| `web/` | React 19, TypeScript, Vite, Tailwind 4, Leaflet + Geoman | Antara muka syarikat dan pegawai dalam Bahasa Melayu |
| `data/reference/` | GeoJSON | Sempadan Pahang sementara (geoBoundaries, ODbL) |
| `scripts/` | Python | Ujian senario padanan permit terhadap API yang berjalan |

Worker tidak menyentuh pangkalan data. Ia mengambil job melalui `/api/internal` (kunci `X-Worker-Key`) dan menghantar poligon perubahan kembali. API membuat keputusan padanan permit dan mencipta amaran.

## Menjalankan untuk pembangunan

Keperluan: Docker, .NET 8 SDK, Node 22+, [uv](https://docs.astral.sh/uv/).

```powershell
docker compose up -d db
```

```powershell
Copy-Item api/ForestGuard.Api/appsettings.Development.example.json api/ForestGuard.Api/appsettings.Development.json
```

Isi `Jwt.Key` (sekurang-kurangnya 32 aksara rawak) dan `Seed.DemoPassword` dalam fail itu. Kemudian, setiap satu dalam terminal berasingan:

```powershell
$env:ASPNETCORE_ENVIRONMENT="Development"; dotnet run --project api/ForestGuard.Api --no-launch-profile --urls http://localhost:5080
```

```powershell
cd worker; uv sync; uv run forestguard-worker run
```

```powershell
cd web; npm install; npm run dev
```

Buka http://localhost:5173. Semasa permulaan pertama, API menjalankan migrasi, mengimport sempadan negeri dan menjana 357 tile 0.1°. Ia juga mencipta akaun demo `admin@`, `supervisor@` dan `officer@forestguard.local` dengan kata laluan daripada `Seed.DemoPassword`. Syarikat mendaftar sendiri di `/register`.

## Menjalankan semua dalam bekas

```powershell
$env:FG_DEMO_PASSWORD="<kata laluan dev>"; $env:FG_JWT_KEY="<rentetan rawak 48 aksara>"; docker compose --profile full up -d --build
```

Web di http://localhost:5173 (nginx, `/api` diproksi ke API), API di http://localhost:5080, dan worker berjalan di latar belakang. Fail bukti disimpan dalam volum `objdata`. Untuk S3, tetapkan `Storage__Provider=S3` serta `Storage__Bucket`, `Storage__ServiceUrl` dan kelayakan AWS standard.

## Ujian

```powershell
cd worker; uv run pytest -q
```

```powershell
worker/.venv/Scripts/python scripts/verify_permit_matching.py
```

Skrip kedua memerlukan API dev yang sedang berjalan. Ia mencipta permit ujian (aktif, tamat tempoh, digantung, belum sah) dan zon dilindungi dalam sel 0.1° yang kosong. Kemudian ia menghantar hasil worker sintetik dan menyemak padanan permit, penciptaan amaran, keutamaan dan penindasan pemerhatian berulang (10 semakan).

Pilot satelit sebenar tanpa API:

```powershell
cd worker; uv run forestguard-worker pilot --bbox 102.20,3.30,102.30,3.40 --before 2022-04-01/2022-09-30 --after 2024-04-01/2024-09-30 --out output/pilot
```

## Peranan

| Peranan | Boleh |
|---|---|
| Pemohon / Ketua pasukan (syarikat) | Draf, lukis, muat naik dokumen, hantar dan tarik balik permohonan; lihat permit syarikat sendiri |
| Pegawai | Semak permohonan, sahkan syarikat, daftar permit legasi, urus amaran dan siasatan, masukkan job |
| Penyelia | Semua tugas pegawai, ditambah meluluskan atau menolak permit, meminda sempadan, dan menukar status permit |
| Pentadbir | Pengguna, import lapisan geospatial, giliran semua tile |

## Peraturan keputusan amaran (ringkas)

Tetingkap pemerhatian ialah [tamat garis dasar, pemerhatian terakhir].

- **Dalam permit aktif**: ≥ 95% bertindih dengan permit yang sah dalam tetingkap, atau kawasan di luar < 0.5 ha. Tiada amaran.
- **Separa di luar / di luar / permit tamat tempoh / digantung / belum sah**: amaran dicipta.
- **Keutamaan tinggi**: zon dilindungi, permit tamat tempoh atau digantung, atau ≥ 5 ha di luar permit. **Sederhana**: kategori hutan diketahui. **Rendah**: tiada lapisan hutan (jurang data).
- Perubahan yang ≥ 50% bertindih dengan pengesanan dalam 400 hari lepas ditanda sebagai pemerhatian berulang dan tidak mencipta amaran baharu.

## Had semasa

- Belum ada lapisan rasmi Hutan Simpanan Kekal, kompartmen atau kawasan dilindungi. Semua amaran dikelaskan "Tidak dikelaskan (jurang data)" sehingga data daripada Jabatan Perhutanan diimport melalui halaman Lapisan rujukan.
- Penanaman semula ladang kelihatan sama seperti pembalakan dalam imej optik. Tebangan terpilih di bawah kanopi tidak dikesan dengan andal. Sentinel-1 dicatat sebagai kerja masa depan.
- Penjadualan automatik (`Monitoring:AutoSchedule`) dimatikan secara lalai. Job dimasukkan dari halaman Imej satelit.
- Tiada e-mel atau pemberitahuan luar. Belum ada aliran tetapan semula kata laluan.

## Atribusi data dan kod

- Imej: Copernicus Sentinel-2 melalui Microsoft Planetary Computer.
- Peta asas: © OpenStreetMap contributors.
- Sempadan negeri: geoBoundaries gbOpen (ODbL), sebagai pengganti sementara data rasmi.
- Logik indeks dan ambang perubahan diadaptasi daripada [lubna-ishaq/satellite-change-detection](https://github.com/lubna-ishaq/satellite-change-detection) (MIT).
- Repositori tanpa lesen (`web-gis-platform`, `MapProject`) hanya dirujuk dari segi idea; tiada kod disalin.
