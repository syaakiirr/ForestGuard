# Laporan Fasa 0: kebolehlaksanaan data dan pengesanan

Tarikh: 13 Disember 2026. Skop: membuktikan bahawa imej Sentinel-2 yang tersedia secara terbuka boleh mengesan kehilangan litupan hutan di Pahang pada skala yang berguna sebelum membina sistem penuh (dokumen seni bina §11, Fasa 0).

## Soalan yang dijawab

| Soalan | Jawapan |
|---|---|
| Adakah imej Sentinel-2 L2A boleh diperoleh tanpa kelayakan berbayar? | Ya. Katalog STAC Microsoft Planetary Computer, aset ditandatangani tanpa akaun. |
| Cukupkah imej bebas awan di Pahang? | Ya untuk komposit 6 bulan musim yang sama: 19 tarikh (2022) dan 21 tarikh (2024) bagi kawasan pilot, 100% piksel sah selepas penopengan SCL. Tidak cukup untuk tetingkap pendek semasa monsun timur laut (Nov–Mac). |
| Bolehkah pembersihan ≥ 0.5 ha dikesan? | Ya. 23 poligon, 23.18 ha dalam kawasan pilot 10 × 10 km, disemak secara visual sebagai pembukaan sebenar. |
| Berapa lama satu tile 0.1°? | Kira-kira 15 minit (883 s) dengan 12–20 imej setiap tempoh, termasuk muat turun. Pahang ialah 357 tile. |

## Kaedah

- Sumber: `sentinel-2-l2a` melalui `pystac-client` + `planetary-computer`, dimuat dengan `odc-stac` ke satu grid UTM 10 m (EPSG:32648 untuk kebanyakan Pahang).
- Radiometri: offset BOA −1000 untuk baseline pemprosesan ≥ 04.00 (imej dari 25 Jan 2022).
- Topeng awan: kelas SCL 4, 5, 6 dan 7 sahaja, awan dan bayang dikembangkan 2 piksel. OmniCloudMask disokong sebagai pilihan (`FG_OMNICLOUDMASK=1`).
- Komposit: median per piksel bagi setiap tempoh, dengan bilangan pemerhatian dan hingar MAD.
- Peraturan kehilangan (`fg-spectral-delta` 0.1.0):
  - hutan sebelum: NDVI ≥ 0.60 dan NBR ≥ 0.35
  - perubahan: ΔNDVI ≤ −0.15, ΔNBR ≤ −0.20, NDVI selepas < 0.60, dan |ΔNDVI| > 2 × hingar gabungan
  - pembersihan morfologi, unit pemetaan minimum 0.5 ha, kemudian pemvektoran
- Skor 0–1 ialah kekuatan perubahan, bukan kebarangkalian pelanggaran.
- Kod rujukan: idea indeks dan ambang diadaptasi dengan atribusi daripada `lubna-ishaq/satellite-change-detection` (MIT).

## Kawasan pilot

Kemasul, Pahang (102.20–102.30 E, 3.30–3.40 N). Ladang dan hutan simpan bercampur, dengan pembukaan blok yang jelas.

![Komposit sebelum (Apr–Sep 2022), selepas (Apr–Sep 2024) dan kehilangan yang dikesan (merah)](img/pilot_kemasul_overview.png)

*Mengandungi data Copernicus Sentinel yang diubah suai (2022, 2024).*

## Penemuan

1. Pembersihan blok besar dalam kawasan ladang dan hutan dikesan dengan sempadan yang kemas.
2. Ambang bersifat konservatif: beberapa pembukaan kecil atau separa (tebangan terpilih, jalan balak sempit) tidak dikesan. Ini disengajakan untuk Fasa 1 kerana amaran palsu lebih merugikan pegawai daripada keciciran kecil, tetapi ambang perlu dikalibrasi dengan data lapangan.
3. Penanaman semula ladang (kelapa sawit, getah) menghasilkan isyarat yang sama dengan pembalakan. Ini tidak boleh dibezakan dengan spektrum sahaja. Lapisan kategori hutan rasmi diperlukan untuk menapisnya.
4. Liputan awan dinilai pada peringkat jubin MGRS, bukan kawasan job. Dengan `maxScenes` rendah (6), hanya 3 tarikh sebelum yang sah (54%) dalam satu ujian, dan satu pembukaan 2.71 ha terlepas. Lalai ditetapkan kepada 12 imej setiap tempoh.

## Had yang diketahui

- Tebangan terpilih di bawah kanopi tidak boleh dikesan dengan andal pada 10 m. Sentinel-1 (radar) dan imej resolusi tinggi dicatat sebagai kerja masa depan.
- Komposit 3 bulan semasa monsun mungkin tiada piksel sah. Job ditandakan `InsufficientImagery` dan tile dipaparkan sebagai "menunggu imej", bukan "tiada perubahan".
- Sempadan negeri yang digunakan ialah geoBoundaries (ODbL), bukan data rasmi JUPEM.

## Keputusan yang diperlukan daripada Jabatan Perhutanan

1. Lapisan rasmi: Hutan Simpanan Kekal, kompartmen, daerah hutan, rizab hidupan liar, taman negara, serta kebenaran bertulis untuk menggunakannya.
2. Senarai permit sedia ada dengan sempadan (shapefile atau GeoJSON) untuk diimport sebagai permit legasi.
3. Ambang operasi: MMU (0.5 ha?), kitaran pemantauan (30 hari?), dan definisi keutamaan tinggi.
4. Set pengesahan lapangan: 30–50 lokasi yang diketahui (dibalak / tidak dibalak) untuk mengukur ketepatan dan kalibrasi ambang.
5. Proses rasmi bagi amaran: siapa menerima, tempoh tindak balas, dan format laporan siasatan.
