# Rancangan KaZ

Dokumen ini menjelaskan rancangan dan cara kerjanya sekarang. Bagian yang masih prototipe atau belum tersedia diberi tanda. Aturan produk yang wajib dipatuhi ada di [CLAUDE.md](../CLAUDE.md).

## Skenario acuan

Semua angka fiktif, dalam juta rupiah.

| Komponen | Jumlah |
| --- | ---: |
| Kas saat ini | 20 |
| Pemasukan yang diperkirakan | +8 |
| Gaji, 25 Januari | -18 |
| PO A, barang terlaris | -12 |
| PO B, barang lambat laku | -6 |
| Operasional | -4 |
| **Proyeksi kas 25 Januari** | **-12** |

Piutang yang belum masuk hitungan di atas: Toko X 7 dan Toko Y 5. Setelah target, ada pemasukan yang diperkirakan +8 pada 1 Februari, statusnya belum pasti.

### Hasil yang wajib dibuktikan unit test

| Kondisi | Kas 25 Januari |
| --- | ---: |
| Tanpa tindakan | -12 |
| Rencana 1: Toko X dan Toko Y membayar | 0 |
| Rencana 2: Toko X membayar, PO B ditunda | +1 |
| Toko X mundur ke 28 Januari, PO B tetap ditunda | -6 |
| Rencana 3: kondisi di atas, PO A dibayar separuh | 0 |

Hasil uji: kelima angka lolos unit test di `CashEngineTests` (30 Desember 2026).

Catatan penerapan aturan:

- Rencana 1 dan rencana 3 menyisakan 0, sehingga keduanya diberi peringatan "tanpa cadangan".
- Setelah target, PO B yang ditunda baru bisa dibayar mulai 1 Februari. Sebelum tanggal itu kas menjadi -5, jadi backend menolaknya dan menyarankan 1 Februari. Dengan tanggal itu, kas rencana 2 pada 1 Februari adalah +3.
- Rencana 3 mengandalkan supplier PO A menerima pembayaran separuh. Sebelum supplier setuju, keringanan itu bukan kas pasti.

### Urutan demo

1. Agen mengajukan rencana 1.
2. Pemilik menolak menagih Toko Y ("pelanggan lama, jangan ditagih dulu").
3. Rencana 2 disetujui.
4. Toko X membalas "baru bisa tanggal 28".
5. Agen mengajukan rencana 3.

Agen memilih aksinya sendiri, jadi rencananya bisa berbeda dari urutan ini. Rencana 1 misalnya sering ditambah penundaan PO B. Jika pemilik menolak menagih Toko X, rencana 3 bisa tidak diperlukan. Hasil ujinya ada di [uji-agen.md](uji-agen.md).

## Alur

1. Pemilik menetapkan target.
2. Agen membaca data.
3. Kode menghitung kas.
4. Agen menyusun rencana.
5. Kode menguji rencana lewat simulasi.
6. Pemilik memutuskan setiap aksi.
7. Eksekutor menjalankan aksi yang disetujui.
8. Sistem mencatat log dan memantau.

Jika ada aksi yang ditolak, rencana dihitung ulang. LLM memilih urutan tool, dan urutannya tidak ditulis tetap di kode. Agen berhenti setelah 10 pemanggilan tool.

## Arsitektur

| Bagian | Pilihan |
| --- | --- |
| Backend | ASP.NET Core, satu aplikasi, pola Controller, Service, Repository |
| Frontend | React, TypeScript, Vite |
| Database | PostgreSQL, nominal memakai `numeric(18,2)` |
| LLM | Gemini API lewat interface `ILlmClient`, model utama `gemini-3.5-flash-lite`, cadangan `gemini-3.1-flash-lite`, disimpan di konfigurasi. Alasannya di `docs/uji-agen.md` |
| Pesan | Hanya ke kotak uji. Pemilik bisa membukanya di WhatsApp dan mengirimnya sendiri |

Folder: `backend/KaZ.Api`, `backend/KaZ.Tests`, `frontend`, `docs`.

## Proses latar belakang

1. `POST /api/agent-runs` mencatat run dan langsung menjawab dengan run id.
2. `AgentWorker` menjalankan agen di luar permintaan HTTP. Usahanya diambil dari `agent_runs`, bukan dari token.
3. `GET /api/agent-runs/{id}` memberi langkah terbaru, dan `GET /api/dashboard` memberi isi halaman utama.

Antreannya di memori. Run yang terputus saat aplikasi mati ditandai gagal ketika aplikasi hidup lagi, jadi aplikasi hanya boleh berjalan satu proses.

Setiap `POST /api/demo-session` membuat usaha demo baru yang berlaku 12 jam. Sesi yang sudah lewat dihapus otomatis beserta semua datanya.

Pembuatan sesi dibatasi per IP, dan jalan agen dibatasi per sesi dan per hari untuk seluruh aplikasi. Membaca balasan pelanggan ikut dihitung, sedangkan usulan aturan tidak. Semua angkanya ada di bagian `Demo` di konfigurasi, dan penjelasannya di [deploy.md](deploy.md).

Usaha nyata tidak ikut dihapus pembersih itu, dan batasnya berbeda. Lihat [Usaha nyata](#usaha-nyata).

### Pemeriksaan ulang otomatis

**Prototipe dari branch `ai/pemicu-agen`, belum ditinjau tim.** Agen memeriksa ulang sendiri setelah pemilik menambah invoice, PO, atau perkiraan kas, dan setelah menandai "Sudah dibayar".

1. Setiap perubahan masuk ke `RecheckQueue` di memori, paling banyak satu antrean per usaha. Perubahan berikutnya mengulang waktu tunggu 5 detik (`Demo:RecheckDelay`).
2. `RecheckWorker` menghitung kas dengan mesin kas, tanpa LLM. Jika target aman, atau rencana yang diajukan masih sah dan mencapai target, agen tidak berjalan.
3. Selain itu, run dengan trigger `DataChanged` dicatat dan dijalankan `AgentWorker` seperti run biasa. Penyebabnya disimpan sebagai langkah pertama di `agent_steps`.

- Setelah pemilik menolak aksi, pemeriksaan dilewati sampai pemilik memilih aturan atau menyusun rencana baru.
- Jika agen lain sedang berjalan, pemeriksaan ditunda, lalu dilakukan sekali setelah agen itu selesai. Hanya perubahan data dari pemilik yang mengisi antrean, jadi agen tidak bisa memicu dirinya sendiri. Run otomatis yang gagal tidak diulang.
- Di usaha nyata, menjawab perkiraan yang lewat dan mengubah target juga memicu pemeriksaan.
- Batas per sesi dan per hari tetap berlaku. Jika habis, halaman menampilkan kekurangan kas dari mesin kas, tanpa memanggil LLM.
- Jika rencana baru menggantikan rencana yang sudah disetujui sebagian, halaman memberi tahu bahwa persetujuan lama tidak berlaku. Agen tetap hanya mengusulkan.
- Batasnya: pemeriksaan yang masih menunggu hilang jika aplikasi mati. Kas dihitung lagi pada perubahan data berikutnya.
- Jawaban supplier dan pembayaran sebagian juga memicu pemeriksaan.

### Pemeriksaan pagi

**Prototipe dari branch `ai/harian`, belum ditinjau tim.** Hanya untuk usaha nyata. Waktu dan penyebabnya ditentukan kode, bukan LLM.

1. `MorningCheckWorker` mencari usaha yang jamnya sudah lewat 06.00 di zonanya dan belum diperiksa hari itu, lalu memasukkannya ke `RecheckQueue` yang sama. Usaha yang halamannya tidak dibuka selama 7 hari dilewati. Saat dibuka lagi, usaha itu langsung diperiksa.
2. Agen hanya berjalan jika target tidak tercapai dan tidak ada rencana yang masih sah, seperti pemeriksaan ulang lainnya. Batas harian tetap berlaku.
3. Langkah pertama menyebut penyebabnya, misalnya "Toko X berjanji bayar kemarin, tetapi belum tercatat dibayar". Log hanya menyimpan ID dan tanggalnya. Nama dicari saat ditampilkan.

- `businesses.last_morning_check_on` diisi setelah pemeriksaan selesai. Jadi server yang baru hidup siang hari tetap memeriksa sekali, dan server yang dimulai ulang tidak mengulang.
- Target yang sudah disimpulkan mustahil tidak diserahkan ke agen lagi setiap pagi, kecuali kode menemukan bahwa target itu kini bisa dicapai.
- Aksi yang ditolak pada hari sebelumnya, tetapi aturannya tidak pernah dipilih, tidak menahan pemeriksaan pagi.

## Tool agen

| Tool | Fungsi | Mengubah data |
| --- | --- | --- |
| `proyeksi_kas` | Menghitung kas harian sampai 30 hari setelah target | Tidak |
| `cari_piutang` | Mengambil invoice terbuka dan riwayat bayar | Tidak |
| `cari_po` | Mengambil PO yang belum dibayar dan sisa hari stok | Tidak |
| `baca_aturan_pemilik` | Mengambil larangan dan preferensi pemilik | Tidak |
| `simulasi_rencana` | Menghitung kas jika beberapa aksi dijalankan | Tidak |
| `ajukan_rencana` | Menyimpan rencana yang menunggu persetujuan | Draf saja |
| `usulkan_janji_bayar` | Menangkap tanggal janji dari balasan pelanggan | Draf saja |

Agen tidak punya tool untuk mengirim pesan, mengubah PO, atau menandai lunas.

## Penyamaran nama

Nama pelanggan dan supplier diganti kode, misalnya `PELANGGAN_1`, sebelum dikirim ke LLM. Di teks bebas dari pemilik, nama lengkap dan potongannya ikut disamarkan.

Batasnya: hanya nama yang ada di database yang dikenali. Singkatan, salah ketik, dan nama panggilan yang tidak baku masih bisa lolos ke LLM. Penolakan tetap terikat ke satu aksi, sehingga maksudnya jelas walaupun nama di teks tidak dikenali.

## Penolakan dan aturan

- Aksi yang ditolak otomatis dilarang untuk target kas yang sama, walaupun aturannya tidak dikonfirmasi.
- PO hanya boleh ditunda atau dilunasi setelah tanggal target, karena tanggal yang lebih awal tidak menambah kas target.
- Rencana yang memuat aksi berpengaruh Rp0 terhadap kas target ditolak backend.
- Kalimat tentang cukup atau kurangnya kas dibuat kode. LLM hanya memilih satu atau dua kode alasan per aksi dari daftar tetap.
- Backend memeriksa setiap kode alasan ke data, menolak yang salah, lalu menulis kalimat dan angkanya. `RIWAYAT_TEPAT_WAKTU` hanya sah untuk rata-rata telat 0 hari.
- PO barang terlaris tidak boleh ditunda atau dibayar separuh jika rencana tetap memenuhi target tanpa aksi itu. Jika terpaksa disentuh, kartunya menampilkan peringatan sisa hari stok.
- **Bayar separuh lebih dulu (prototipe dari branch `ai/kualitas`).** PO barang terlaris tidak boleh ditunda seluruhnya jika membayar separuh pada tanggal yang sama sudah mencapai target. Aturan ini hanya berlaku jika supplier menerima bayar sebagian, pemilik tidak melarangnya, dan separuhnya belum dibayar.
- **Kas setelah target (prototipe dari branch `ai/kualitas`).** Tanggal baru PO ditolak jika membuat kas setelah target turun di bawah batas minimum, padahal tanggal yang lebih akhir bisa mencegahnya. Kode menyarankan tanggal paling awal yang cukup. Jika semua tanggal sampai 30 hari setelah target tetap kurang, rencana diterima dengan peringatan.
- Penolakan karena dua aturan itu menyertakan `aksi_saran`, yaitu rencana yang sama setelah diperbaiki kode, lengkap dengan kode alasan yang benar. Agen tetap memilih sendiri apa yang diajukan berikutnya.
- Jika aksinya tidak bisa dipakai atau agen salah mengaku mustahil, jawaban tool menyertakan `masih_bisa_dipakai`, yaitu aksi yang masih diizinkan dan menambah kas target.
- Dua pemanggilan terakhir hanya untuk mengajukan. Jika agen memanggil tool lain di sana, kode mengingatkan rencana terakhir yang sudah lolos hitungan.
- Aksi diberi label opsional jika target tetap tercapai tanpanya, selama aksi lain tetap berjalan.
- Aturan yang dikonfirmasi pemilik juga berlaku untuk target berikutnya, sampai masa berlakunya habis.

## Persetujuan dan eksekusi

1. `POST /api/plan-actions/{id}/approve` menyetujui satu aksi. Halaman mengirim balik hash isi yang ditampilkan, jadi isi lain tidak ikut disetujui.
2. `POST /api/plans/{id}/execute` menjalankan rencana. Jawabannya 409 selama masih ada aksi yang belum disetujui.
3. Sebelum berjalan, eksekutor mencocokkan catatan di `approvals` dengan hash isi terbaru, lalu memeriksa ulang status invoice, status PO, aturan pemilik, dan simulasi kas.
4. Semua aksi berjalan dalam satu transaksi, atau tidak ada yang berjalan. Baris rencana dikunci, dan `outbound_messages.action_id` unik, sehingga permintaan yang diulang tidak membuat pesan kedua.

- Hash mencakup jenis aksi, sasaran, tanggal, penerima, dan isi pesan. Jika berubah, persetujuan aksi itu batal dan aksinya kembali menunggu.
- Pesan ditulis kode dari data, bukan LLM. Pesan hanya disimpan di `outbound_messages` sebagai kotak uji, dan KaZ tidak mengirim apa pun.
- Aksi yang sudah dijalankan punya tombol "Buka di WhatsApp" (`https://wa.me/?text=...`) tanpa nomor. Pemilik memilih penerima dan mengirimnya sendiri. KaZ tidak tahu pesannya jadi dikirim atau tidak, jadi halaman tidak menulis "terkirim".
- Menjalankan rencana tidak mengubah invoice, PO, atau kas, karena pelanggan belum membayar dan supplier belum setuju.
- Aksi yang sudah disetujui masih bisa ditolak sebelum dijalankan.
- Setelah rencana dijalankan, versi baru hanya dibuat jika target tidak lagi tercapai, misalnya karena janji bayar pelanggan mundur.

## Balasan pelanggan dan rencana lanjutan

1. `POST /api/plan-actions/{id}/reply` menerima teks balasan yang ditempel pemilik, hanya untuk tagihan yang aksinya sudah dijalankan. LLM hanya menangkap tanggal janji lewat `usulkan_janji_bayar`.
2. `POST /api/inbound-messages/{id}/confirm` menyimpan tanggal yang disetujui atau diubah pemilik ke `invoices.promised_date`. Sebelum itu, kas tidak berubah.
3. Kas dihitung ulang. Jika target tidak lagi tercapai, agen langsung menyusun rencana lanjutan.

- Aksi yang sudah dijalankan menjadi dasar hitungan rencana lanjutan. Agen hanya mengajukan aksi tambahan, dan backend menolak aksi untuk invoice atau PO yang sama. Jadi tidak ada pihak yang menerima pesan kedua untuk hal yang sama.
- Tagihan dengan janji bayar dihitung sebagai kas dijanjikan pada tanggal janjinya. Janji yang melewati 30 hari setelah target tidak dihitung. Janji yang tanggalnya sudah lewat juga tidak dihitung, dan tagihannya boleh ditagih lagi dengan status belum pasti.
- Jika LLM gagal atau balasan tidak menyebut waktu yang jelas, tanggalnya diisi pemilik. Kode tidak menebak.

## Jawaban supplier

**Prototipe dari branch `ai/harian`, belum ditinjau tim.** Pemilik mencatat jawaban supplier di kartu aksi PO yang sudah dijalankan. LLM tidak dipakai dan agen tidak punya jalan ke sini.

| Jawaban | Akibat |
| --- | --- |
| Setuju menunda | `pay_date` PO berubah ke tanggal yang disepakati dan dihitung pasti. Pemilik boleh mengubah tanggalnya |
| Setuju separuh | PO punya dua jadwal bayar: separuh di `pay_date`, sisanya di `remainder_pay_date`. Keduanya pasti |
| Menolak | Aksi tidak dihitung lagi dan tidak bisa diajukan ulang untuk target yang sama, lalu kas diperiksa ulang |

- Selama supplier belum menjawab, keringanan tetap berstatus belum pasti.
- Kesepakatan disimpan di PO, jadi tetap berlaku setelah target berganti. PO yang jadwalnya sudah disepakati tidak diminta berubah lagi.
- Permintaan dari target sebelumnya yang belum dijawab tampil di daftar PO. Penolakannya hanya berlaku untuk target asalnya.
- Jawaban hanya bisa dicatat sekali. Tanggalnya harus setelah jadwal semula dan tidak sebelum hari ini.

## Data dari pemilik

1. `POST /api/invoices` dan `POST /api/purchase-orders` menambah invoice atau PO, untuk pelanggan atau supplier lama maupun baru.
2. `POST /api/cash-entries` menambah perkiraan kas. Kas nyata tidak bisa diisi lewat form.
3. `POST /api/invoices/{id}/paid` dan `POST /api/purchase-orders/{id}/paid` mencatat pembayaran lunas atau sebagian setelah pemilik mengonfirmasi di halaman. Isinya nominal yang dibayar dan sisa yang dilihat pemilik.

- Semua isian diperiksa di server. Batasnya 50 data tambahan per sesi (`Demo:RowsPerSession`), dihitung bergantian sehingga permintaan bersamaan tidak bisa melewatinya. Pembayaran tidak memakai jatah ini. Usaha nyata punya [batas sendiri](#usaha-nyata).
- Pembayaran dan kas nyata disimpan dalam satu transaksi. Kas berubah sebesar yang dibayar, dan sisanya tetap dihitung. Status menjadi `Paid` saat sisanya nol.
- Pada PO dengan dua jadwal, pembayaran menutup jadwal yang paling dekat lebih dulu. Ini juga berlaku untuk PO yang direncanakan dibayar separuh.
- Tanggal pembayaran selalu "hari ini" dari `CashData.Today`, yaitu awal proyeksi mesin kas. Di demo itu tanggal catatan kas nyata terakhir, bukan jam server. Tanggal lain akan menggeser awal proyeksi dan membuang perkiraan sebelum tanggal itu.
- Pembayaran hanya berhasil jika sisanya masih sama dengan yang dilihat pemilik, jadi klik kedua dijawab 409 dan kas tidak dicatat dua kali.
- Setelah 2.000 baris kas nyata, hanya pelunasan yang masih bisa dicatat.
- Sisa stok PO disimpan bersama tanggal pengisiannya, lalu berkurang satu hari setiap hari sampai nol.
- Agen tidak punya tool untuk menambah data atau mencatat pembayaran, tetapi perubahan data bisa memulai [pemeriksaan ulang otomatis](#pemeriksaan-ulang-otomatis). Jika rencana lama tidak bisa dihitung lagi dan agen tidak berjalan, halaman meminta pemilik menyusun ulang.
- **Belum tersedia:** pembatalan pembayaran.

## Tanya KaZ

**Prototipe dari branch `ai/chat`, belum ditinjau tim.** Kotak tanya kecil di halaman Ringkasan. Alur rencana dan persetujuan tidak berubah. Setiap pertanyaan berdiri sendiri, karena riwayat dan isinya tidak disimpan.

| Tool | Fungsi | Akses |
| --- | --- | --- |
| `lihat_kas`, `lihat_tagihan`, `lihat_po`, `lihat_rencana` | Membaca data, balasan pelanggan, alasan aksi, dan aturan | Baca saja |
| `simulasi` | Menghitung "bagaimana kalau" di memori dengan mesin kas | Tidak menyimpan |
| `usulkan_aturan` | Menyiapkan usulan aturan dari arahan pemilik | Baru tersimpan setelah pemilik menekan "Simpan aturan" |
| `arahkan_ke_tombol` | Menunjukkan tombol untuk permintaan yang mengubah data | Kalimat dari kode |
| `perkenalan` | Menjawab sapaan dan "kamu bisa apa?" | Kalimat dari kode |

Batas di kode:

- `ChatTools` hanya menerima data yang sudah dibaca, jadi tidak punya jalan ke database atau ke layanan yang menulis. Usaha selalu diambil dari token.
- Paling banyak 300 karakter per pesan, 4 tool per pesan, jeda 3 detik, dan satu pertanyaan dalam satu waktu. Jatahnya 15 per sesi demo atau per hari untuk usaha nyata, dan 60 per hari untuk seluruh aplikasi, terpisah dari jalan agen. Semua angka ada di bagian `Chat` di konfigurasi.
- Pertanyaan yang gagal dijawab Gemini tetap memakai jatah. Pesan yang ditolak dan sapaan yang dikenali kode tidak.
- Selama agen berjalan di usaha itu, chat ditutup. Jika agen mulai di tengah jawaban, chat berhenti. Chat juga tidak menunggu saat Gemini menjawab 429.

Perlindungan dari prompt injection:

- Pesan kosong, terlalu panjang, atau berisi karakter kontrol ditolak sebelum sampai ke Gemini. Tidak ada daftar kata terlarang.
- Pertanyaan dikirim sebagai `pertanyaan_pemilik`, dan kategori kas, tujuan, alasan aturan, serta balasan pelanggan sebagai `teks_data`. Nama diganti kode.
- Jawaban tanpa tool selalu diganti kalimat di luar topik dari kode.
- Jawaban berisi HTML, tautan, kode internal, kutipan instruksi sistem, atau pengakuan telah mengubah data tidak ditampilkan. Gantinya ringkasan dari kode.
- Setiap nominal dan tanggal dicocokkan dengan hasil tool pertanyaan itu, dengan angka atau kata. Nominal juga harus cocok dengan tanggal, pihak, dan "dengan rencana" atau "tanpa rencana" yang disebut bersamanya. Persentase dan hitungan LLM sendiri ditolak.

Setelah aturan dari chat disimpan (`POST /api/owner-rules`):

- Rencana yang diajukan dan melanggar aturan itu tidak bisa disetujui atau dijalankan lagi, termasuk aksi lain di dalamnya.
- Agen hanya berjalan jika target yang tadinya tercapai menjadi tidak tercapai. Selain itu, pemilik hanya diberi tahu bahwa aturannya tersimpan.

Batas yang masih ada:

- Kode tidak bisa menilai kebenaran kalimat tanpa angka, misalnya alasan yang kurang lengkap atau pengeluaran yang tidak disebut.
- Instruksi sistem yang ditulis ulang dengan kata lain tidak selalu dikenali. Instruksi itu tidak berisi rahasia.
- Beberapa sesi demo dari satu orang bisa menghabiskan jatah 60 pertanyaan per hari.

## Usaha nyata

**Prototipe dari branch `ai/usaha-nyata`, belum ditinjau tim.** Pemilik grosir bisa memakai KaZ untuk usahanya sendiri. Mode demo tidak berubah.

1. `POST /api/business` membuat usaha yang berisi saldo kas dan satu target saja. Jawabannya kode akses acak 20 karakter (100 bit) yang tampil sekali. Database hanya menyimpan hash SHA-256.
2. `POST /api/business/session` menukar kode dengan token 12 jam, sama seperti token demo.
3. `GET /api/business` memberi hari ini, perkiraan yang lewat, dan keadaan target. Halaman membacanya lebih dulu.
4. `DELETE /api/business` menghapus usaha milik token itu beserta semua datanya, setelah pemilik mengetik nama usahanya. Cara hapusnya sama dengan pembersih demo. Ditolak selama agen berjalan.

- **Data pribadi:** tidak ada isian email atau nomor HP. Form awal mewajibkan centang "Saya memakai nama samaran, bukan data pribadi asli". Pembuatan usaha baru bisa ditutup lewat `Business:IsCreationOpen`.
- **Hari ini:** `CashData.Today` dipakai mesin kas, agen, form, dan pembayaran. Usaha nyata memakai jam server di zona usahanya: WIB +7, WITA +8, WIT +9. Selisihnya tetap, jadi tidak bergantung pada zona waktu server.
- **Perkiraan yang lewat:** halaman bertanya "Sudah terjadi?". Pemilik mencatatnya sebagai kas nyata dengan nominal dan tanggal sebenarnya, memindahkan tanggal, atau menghapusnya. Sebelum dijawab, kas keluar tetap dihitung hari ini dan kas masuk tidak dihitung, supaya kas tidak terlihat lebih besar dari kenyataan.
- **Target:** mengubah target membatalkan rencana yang belum dijalankan beserta persetujuannya. Setelah tanggalnya lewat dan semua perkiraan sampai tanggal itu dijawab, kode mencatat kas akhir dan hasilnya, lalu meminta target baru. Kas akhir hanya dari kas nyata sampai tanggal target.
- **Batas agen:** 10 kali per usaha per hari di zona usahanya. Semua usaha nyata bersama-sama paling banyak 40 dari 100 kali per hari, jadi demo selalu punya sedikitnya 60.
- **Percobaan masuk:** 30 kode salah per IP dalam 15 menit. Kode yang benar tidak dihitung.
- **Setiap pagi** kas diperiksa sekali. Lihat [Pemeriksaan pagi](#pemeriksaan-pagi).
- **Belum tersedia:** mengganti kode akses, mengoreksi kas nyata yang salah catat, dan mengisi ulang sisa stok PO yang sudah dicatat.

## Skema database

Ada 17 tabel: 15 dari rancangan awal, ditambah `agent_usage` untuk batas harian dan `chat_messages` untuk jatah Tanya KaZ. Tabel `users` dari rancangan awal tidak dibuat, karena demo tidak memakai login dan usaha nyata memakai kode akses. Semua tabel data usaha memiliki `business_id`, walaupun tidak ditulis di bawah.

| Tabel | Kolom |
| --- | --- |
| `businesses` | id, name, is_demo, expires_at, time_zone, access_code_hash, last_opened_at, last_morning_check_on. Empat kolom terakhir hanya untuk usaha nyata, dan constraint melarang usaha nyata punya expires_at |
| `customers` | id, name, email, avg_days_late |
| `suppliers` | id, name, email, allows_partial_payment |
| `invoices` | id, customer_id, amount, paid_amount, due_date, promised_date, status |
| `purchase_orders` | id, supplier_id, amount, paid_amount, pay_date, remainder_pay_date, is_schedule_agreed, stock_days_left, stock_counted_on, is_best_seller, is_shipped, status |
| `cash_entries` | id, entry_date, amount, direction, category, is_forecast, certainty |
| `cash_goals` | id, description, target_date, minimum_cash, status, final_cash, closed_at |
| `owner_rules` | id, customer_id, supplier_id, rule_type, reason, valid_until |
| `plans` | id, goal_id, version, projected_cash, explanation, status |
| `plan_actions` | id, plan_id, action_type, target_id, cash_impact, certainty, payload, status, idempotency_key, supplier_answer, agreed_date |
| `approvals` | id, action_id, decision, reason, payload_hash, decided_at |
| `outbound_messages` | id, action_id, recipient, body, status, sent_at |
| `inbound_messages` | id, invoice_id, body, proposed_date, confirmed_at |
| `agent_runs` | id, goal_id, trigger, status, started_at, finished_at |
| `agent_steps` | id, run_id, step_no, tool_name, input, output, duration_ms, token_count, model |
| `chat_messages` | id, sent_at. Isi pertanyaan dan jawabannya tidak disimpan |
| `agent_usage` | day, run_count, business_run_count, chat_count. Tidak punya `business_id`, karena berlaku untuk seluruh aplikasi |

- Jenis aksi: `COLLECT_INVOICE`, `POSTPONE_PO`, `PARTIAL_PAY_PO`.
- Status aksi: `PENDING`, `APPROVED`, `REJECTED`, `EXECUTED`, `FAILED`. `FAILED` belum dipakai, karena aksi yang tidak lolos pemeriksaan tidak dijalankan.

## Batas MVP

**Dibuat:**

- Sesi demo tanpa login dengan data terpisah
- Usaha nyata dengan kode akses (prototipe, lihat [Usaha nyata](#usaha-nyata))
- Proyeksi dan simulasi
- Tiga jenis aksi
- Persetujuan
- Kotak uji untuk pesan
- Balasan pelanggan yang ditempel manual
- Form invoice, PO, dan perkiraan kas
- Tombol "Sudah dibayar" oleh pemilik, lunas atau sebagian
- Jawaban supplier yang dicatat pemilik
- Pemeriksaan pagi untuk usaha nyata
- Tombol "Buka di WhatsApp" tanpa nomor
- Log agen
- Tanya KaZ (prototipe, lihat [Tanya KaZ](#tanya-kaz))
- Tombol reset

**Ditunda:**

- Banyak cabang
- Impor CSV
- Integrasi bank
- Prediksi machine learning
- Kirim WhatsApp otomatis
- Pembatalan pembayaran yang sudah dicatat
- Aplikasi mobile
