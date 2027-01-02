# KaZ

KaZ (nama sementara) adalah aplikasi web berisi agen AI yang membantu pemilik grosir kecil mencapai satu target kas, misalnya "gaji tanggal 25 harus terbayar". Agen menyusun rencana, kode memeriksa angkanya, dan pemilik menyetujui setiap aksi.

Dibuat untuk Tech League 2026, cabang Software Development, GDGoC IPB.

## Masalah

Grosir kecil menjual dengan tempo. Uang dari pelanggan datang belakangan, sedangkan gaji dan pembayaran ke supplier punya tanggal tetap. Pemilik harus memutuskan siapa yang ditagih, PO mana yang dibayar, dan PO mana yang ditunda, lalu menghitung akibatnya pada kas.

KaZ menghitung kas harian sampai 30 hari setelah target, lalu mengusulkan kombinasi aksi yang membuat kas cukup. Jika target tidak bisa tercapai, KaZ mengatakannya.

Rumusan masalah ini berasal dari tim. Data wawancara pemilik grosir: belum ada.

## Pengguna

Gen Z yang memiliki atau mengelola grosir kecil, menerima pesanan lewat WhatsApp, menjual dengan tempo, dan mengurus kasnya sendiri. Ada dua cara memakainya:

| Cara | Isi |
| --- | --- |
| Coba demo | Usaha fiktif dengan data sendiri untuk setiap pengunjung, tanpa login, berlaku 12 jam |
| Usaha sendiri | Pemilik membuat usaha dan mendapat kode akses. Hanya nama samaran yang boleh diisi. Masih prototipe |

## Cara kerja agen

1. Pemilik menetapkan target kas, tanggalnya, dan batas minimum kas.
2. LLM memilih tool untuk membaca data dan mencoba kombinasi aksi. Urutannya tidak ditulis di kode, dan jumlahnya paling banyak 10 pemanggilan.
3. Kode menghitung kas untuk setiap kombinasi. LLM tidak menghitung uang.
4. Agen mengajukan rencana. Backend menghitung ulang dan menolak rencana yang belum lolos, lalu memberi tahu alasannya supaya agen memperbaikinya.
5. Pemilik menyetujui atau menolak setiap aksi sendiri-sendiri. Aksi yang ditolak bisa menjadi aturan, lalu agen menyusun versi baru.
6. Setelah semua aksi disetujui, eksekutor memeriksa ulang data dan menyimpan pesan ke kotak uji. KaZ tidak mengirim pesan sendiri.
7. Jika pelanggan mundur, supplier menolak, atau data berubah, kas dihitung lagi. Agen berjalan lagi hanya jika target tidak tercapai.

Jenis aksinya tiga: tagih invoice, tunda PO, dan bayar separuh PO.

| Tool | Fungsi |
| --- | --- |
| `proyeksi_kas` | Kas harian sampai 30 hari setelah target |
| `cari_piutang` | Invoice terbuka dan riwayat bayar pelanggan |
| `cari_po` | PO yang belum dibayar dan sisa hari stok |
| `baca_aturan_pemilik` | Larangan pemilik dan aksi yang pernah ditolak |
| `simulasi_rencana` | Kas jika beberapa aksi dijalankan |
| `ajukan_rencana` | Menyimpan draf yang menunggu persetujuan |

Agen tidak punya tool untuk mengirim pesan, mengubah PO, atau mencatat pembayaran. Nama pelanggan dan supplier diganti kode sebelum dikirim ke LLM.

Backend menolak rencana yang:

- belum mencapai target, melanggar aturan pemilik, atau memuat aksi tanpa pengaruh pada kas target,
- menyentuh PO barang terlaris padahal target tercapai tanpanya,
- menunda seluruh PO barang terlaris padahal membayar separuh sudah cukup,
- memilih tanggal PO yang membuat kas setelah target turun di bawah batas minimum, padahal tanggal lain bisa mencegahnya.

## Arsitektur

```mermaid
flowchart LR
    pemilik([Pemilik]) --> web[Halaman React]
    web -->|HTTP dengan token| api[Controller]

    subgraph backend[Satu aplikasi ASP.NET Core]
        api --> svc[Service: data, pembayaran, balasan, jawaban supplier]
        api -->|setuju dan jalankan| exec[ApprovalService: persetujuan dan eksekutor]
        api -->|susun rencana| queue[Antrean di memori]
        svc -->|data berubah| recheck[Pemeriksaan ulang]
        pagi[Pemeriksaan pagi] --> recheck
        recheck -->|target tidak tercapai| queue
        queue --> agent[Agen: memilih tool]
        agent --> policy[PlanPolicy: aturan dan penolakan]
        policy --> engine[CashEngine: hitung kas]
        exec --> policy
        recheck --> engine
    end

    agent <-->|nama sudah disamarkan| gemini[Gemini API]
    svc --> db[(PostgreSQL)]
    agent -->|draf rencana dan log| db
    exec -->|pesan ke kotak uji| db
```

| Bagian | Teknologi |
| --- | --- |
| Backend | ASP.NET Core (.NET 10), EF Core, pola Controller, Service, Repository |
| Frontend | React, TypeScript, Vite |
| Database | PostgreSQL |
| LLM | Gemini API. Model utama `gemini-3.5-flash-lite`, cadangan `gemini-3.1-flash-lite` |

Rinciannya ada di [docs/rancangan.md](docs/rancangan.md).

## Menjalankan

Yang diperlukan: .NET SDK 10, Node.js, PostgreSQL, dan kunci Gemini API. CI memakai Node.js 24 dan PostgreSQL 17. Jalankan semua perintah dari folder utama repo.

1. Buat database kosong bernama `kaz`.
2. Simpan rahasia di luar repo. Ganti bagian dalam `<...>`:

   ```bash
   dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Database=kaz;Username=postgres;Password=<password>" --project backend/KaZ.Api
   dotnet user-secrets set "Gemini:ApiKey" "<kunci>" --project backend/KaZ.Api
   ```

3. Siapkan tabel dan paket frontend:

   ```bash
   dotnet tool restore
   dotnet ef database update --project backend/KaZ.Api
   npm install --prefix frontend
   ```

4. Jalankan backend dan frontend di dua terminal:

   ```bash
   dotnet run --project backend/KaZ.Api --launch-profile http
   ```

   ```bash
   npm run dev --prefix frontend
   ```

5. Buka `http://localhost:5173`, lalu pilih "Coba demo".

Untuk Docker dan environment variable, lihat [docs/deploy.md](docs/deploy.md).

## Menjalankan test

```bash
dotnet test backend/KaZ.slnx
npm run lint --prefix frontend
npm run build --prefix frontend
```

- Test memakai LLM palsu, jadi tidak memanggil Gemini. Dua test yang memanggil Gemini asli dilewati, kecuali `KAZ_GEMINI_LIVE` diisi.
- Test database memakai database terpisah bernama `kaz_test` di server PostgreSQL yang sama. Jika koneksinya belum diatur, test itu dilewati.
- GitHub Actions menjalankan build, semua test, lint, dan uji container di setiap push.
- Test otomatis untuk frontend: belum ada.

## Hasil uji dengan Gemini asli

Skenario demo lengkap dijalankan 20 kali pada 1 Januari 2027. Isinya: rencana pertama, satu aksi tagih ditolak, rencana kedua dijalankan, pelanggan mundur, lalu rencana ketiga jika diperlukan.

- **10 percobaan pertama: 9 selesai.** Satu gagal karena agen kehabisan 10 langkah sebelum mengajukan rencana ketiga yang lolos.
- **10 percobaan setelah petunjuk tool diperbaiki: 10 selesai.** Rencana ketiga hanya diperlukan di 4 percobaan, jadi kegagalan yang sama masih mungkin muncul.

Semua hasil, termasuk yang gagal, ada di [docs/uji-agen.md](docs/uji-agen.md).

## Batasan

- Belum pernah di-deploy, dan belum pernah dipakai pemilik grosir sungguhan. Semua data di repo ini fiktif.
- Pesan hanya disimpan di kotak uji. Pemilik bisa membukanya di WhatsApp dan mengirimnya sendiri. KaZ tidak tahu pesannya jadi dikirim atau tidak.
- Balasan pelanggan dan jawaban supplier dicatat pemilik secara manual.
- Aplikasi hanya boleh berjalan satu proses, karena antreannya ada di memori.
- Agen bisa kehabisan 10 langkah tanpa menghasilkan rencana. Pemilik perlu menjalankannya lagi.
- Agen bergantung pada Gemini API. Jika layanannya gagal atau kuotanya habis, kas tetap dihitung tetapi rencana baru tidak dibuat.
- Nama yang tidak ada di database, singkatan, dan salah ketik bisa lolos dari penyamaran.
- Kode akses yang hilang tidak bisa dipulihkan, dan pembayaran yang sudah dicatat tidak bisa dibatalkan.
- Tidak ada impor data, integrasi bank, atau banyak cabang.

## Pemakaian AI

- **Di dalam aplikasi:** Gemini memilih tool, aksi, tanggal, dan kode alasan. Gemini juga mengusulkan aturan dari alasan penolakan dan menangkap tanggal janji dari balasan pelanggan. Hitungan, pemeriksaan, pesan, dan kalimat berisi angka dibuat kode.
- **Saat membuat aplikasi:** sebagian besar kode, test, tampilan, dan dokumen ditulis dengan bantuan Claude, termasuk logika inti. Daftar lengkapnya, beserta kolom peninjau dari tim, ada di [docs/pemakaian-ai.md](docs/pemakaian-ai.md).
