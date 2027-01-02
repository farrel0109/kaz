# Menjalankan KaZ di server

Belum ada deploy. Dokumen ini berisi hal yang perlu disiapkan.

## Environment variable

Dua garis bawah (`__`) memisahkan bagian konfigurasi. Nilai bawaan ada di `backend/KaZ.Api/appsettings.json`, kecuali tiga waktu Gemini yang ada di `GeminiClient.cs`.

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
| `Business__IsCreationOpen` | Tidak | `true` | `false` menutup pembuatan usaha baru. Usaha yang sudah ada tetap bisa masuk, dan demo tidak terpengaruh |
| `Business__CreationsPerIp` | Tidak | `20` | Usaha baru per IP dalam satu jendela waktu |
| `Business__CreationsPerIpWindow` | Tidak | `01:00:00` | Panjang jendela waktu itu |
| `Business__FailedLoginsPerIp` | Tidak | `30` | Kode salah per IP dalam satu jendela waktu. Kode yang benar tidak dihitung |
| `Business__FailedLoginsWindow` | Tidak | `00:15:00` | Panjang jendela waktu itu |
| `Business__RowsPerBusiness` | Tidak | `1000` | Invoice, PO, dan baris kas di satu usaha nyata |
| `Business__RunsPerDay` | Tidak | `10` | Jalan agen per usaha nyata per hari, menurut zona waktu usahanya |
| `Business__MorningCheckAt` | Tidak | `06:00:00` | Jam mulai pemeriksaan pagi di zona waktu usaha |
| `Business__MorningCheckInterval` | Tidak | `00:01:00` | Jarak antar pencarian usaha yang belum diperiksa hari ini |
| `Business__MorningCheckOpenedWithin` | Tidak | `7.00:00:00` | Usaha yang halamannya tidak dibuka selama ini tidak diperiksa |
| `Business__SharedRunsPerDay` | Tidak | `40` | Jalan agen untuk semua usaha nyata bersama-sama per hari UTC. Sisa `Demo__RunsPerDay` selalu tersedia untuk demo |
| `Chat__MaxLength` | Tidak | `300` | Karakter per pertanyaan di Tanya KaZ |
| `Chat__MaxToolCalls` | Tidak | `4` | Pemanggilan tool per pertanyaan |
| `Chat__MessagesPerBusiness` | Tidak | `15` | Pertanyaan per sesi demo, atau per hari untuk satu usaha nyata |
| `Chat__MessagesPerDay` | Tidak | `60` | Pertanyaan per hari UTC untuk seluruh aplikasi, selama memakai paket gratis Gemini. `0` mematikan Tanya KaZ |
| `Chat__MinInterval` | Tidak | `00:00:03` | Jeda antar pertanyaan di satu usaha |
| `Chat__MaxDuration` | Tidak | `00:00:45` | Batas waktu satu jawaban |
| `Gemini__Models__0__Name` | Tidak | `gemini-3.5-flash-lite` | Model utama. Cadangannya `Gemini__Models__1__Name`, bawaannya `gemini-3.1-flash-lite` |
| `Gemini__Models__0__ThinkingLevel` | Tidak | `minimal` | Tingkat berpikir model utama. Untuk cadangan, `Gemini__Models__1__ThinkingLevel` |
| `Gemini__Timeout` | Tidak | `00:00:30` | Batas waktu satu panggilan ke Gemini |
| `Gemini__RetryDelay` | Tidak | `00:00:02` | Jeda sebelum mengulang panggilan yang gagal |
| `Gemini__RateLimitDelay` | Tidak | `00:00:30` | Waktu tunggu saat Gemini menjawab 429 tanpa menyebut lamanya |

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
- Jatah Tanya KaZ terpisah dari jalan agen, tetapi batas 15 permintaan per menit dari paket gratis Gemini dipakai bersama.
- Pengunjung di satu jaringan kampus atau kantor bisa terlihat sebagai satu IP. Naikkan `Demo__SessionsPerIp` dan `Business__FailedLoginsPerIp` jika diperlukan.
- Hitungan kode salah ada di memori, jadi mulai dari nol setelah aplikasi hidup lagi. Kode aksesnya 100 bit, jadi tetap tidak bisa ditebak.
- Pemeriksaan pagi hanya berjalan selama aplikasi hidup. Di layanan yang mematikan aplikasi saat sepi, pemeriksaannya dilakukan setelah aplikasi hidup lagi pada hari itu.
- Kode akses yang hilang tidak bisa dikembalikan, juga oleh pengelola server. Database hanya menyimpan hash-nya.
