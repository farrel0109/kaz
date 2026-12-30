# Menjalankan KaZ di server

Belum ada deploy. Dokumen ini berisi hal yang perlu disiapkan.

## Environment variable

Dua garis bawah (`__`) memisahkan bagian konfigurasi. Nilai bawaan ada di `backend/KaZ.Api/appsettings.json`.

| Nama | Wajib | Bawaan | Fungsi |
| --- | --- | --- | --- |
| `ConnectionStrings__Default` | Ya | tidak ada | PostgreSQL dalam format Npgsql: `Host=...;Database=...;Username=...;Password=...`. Format `postgres://` tidak didukung. **Rahasia** |
| `Gemini__ApiKey` | Ya | tidak ada | Kunci Gemini API. Tanpa ini halaman tetap terbuka, tetapi agen gagal. **Rahasia** |
| `Database__MigrateOnStartup` | Tidak | `false` | `true` untuk menerapkan migration saat aplikasi mulai |
| `DataProtection__KeysPath` | Tidak | `/keys` di Docker | Folder kunci token. Pasang volume di sini, supaya sesi demo bertahan saat container diganti |
| `ASPNETCORE_FORWARDEDHEADERS_ENABLED` | Di balik proxy | `false` | `true` supaya batas per IP memakai alamat pengunjung, bukan alamat proxy. Jangan dinyalakan tanpa proxy, karena alamatnya bisa dipalsukan |
| `ASPNETCORE_HTTP_PORTS` | Tidak | `8080` di Docker | Port aplikasi |
| `Demo__SessionLifetime` | Tidak | `12:00:00` | Umur sesi demo dan tokennya |
| `Demo__CleanupInterval` | Tidak | `00:15:00` | Jeda pembersihan sesi kedaluwarsa |
| `Demo__SessionsPerIp` | Tidak | `20` | Jumlah sesi baru per IP dalam satu jendela waktu |
| `Demo__SessionsPerIpWindow` | Tidak | `01:00:00` | Panjang jendela waktu itu |
| `Demo__RunsPerSession` | Tidak | `10` | Jalan agen per sesi, termasuk membaca balasan pelanggan |
| `Demo__RowsPerSession` | Tidak | `50` | Invoice, PO, dan perkiraan kas yang boleh ditambahkan per sesi |
| `Demo__RunsPerDay` | Tidak | `100` | Jalan agen per hari UTC untuk seluruh aplikasi. `0` mematikan agen |
| `Demo__RecheckDelay` | Tidak | `00:00:05` | Jeda tanpa perubahan data sebelum agen memeriksa ulang sendiri. Harus lebih dari 0 |
| `Gemini__Models__0__Name` | Tidak | `gemini-3.5-flash-lite` | Model utama. Cadangannya `Gemini__Models__1__Name` |

Simpan rahasia di pengaturan server, bukan di repo atau di image.

## Docker

```bash
docker build -t kaz .
docker run -p 8080:8080 -v kaz-keys:/keys --env-file .env kaz
```

`.env` sudah diabaikan Git dan Docker. Halaman dan API ada di alamat yang sama, `http://localhost:8080`.

## Health check

`GET /health` menjawab 200 `Healthy` jika database terhubung dan semua migration sudah diterapkan, selain itu 503. Gemini tidak ikut diperiksa, supaya kuotanya tidak terpakai.

## Batas yang perlu diketahui

- Jalankan **satu** container saja. Antrean agen, antrean pemeriksaan ulang, dan hitungan sesi per IP ada di memori.
- Saat aplikasi mulai, run yang terputus ditandai gagal dan bisa dicoba lagi dari halaman.
- Hitungan sesi per IP kembali ke nol saat aplikasi dimulai ulang. Hitungan jalan agen tersimpan di database.
- Pengunjung di satu jaringan kampus atau kantor bisa terlihat sebagai satu IP. Naikkan `Demo__SessionsPerIp` jika diperlukan.
