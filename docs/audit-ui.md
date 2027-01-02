# Audit tampilan

Branch `ai/audit-ui`, 2 Januari 2027. Audit dijalankan sebelum kode diubah. Nomor 23 dan lebar 1024 px di nomor 10 ditemukan saat pemeriksaan ulang.

## Cara memeriksa

- Build Production (`dotnet publish -c Release` ditambah `frontend/dist`) dengan database terpisah dan data fiktif, dibuka di Chrome.
- Lebar 360, 390, 768, 1024, 1280, dan 1920 px, ditambah 1280 px pada zoom 200%.
- LLM palsu membuat 21 keadaan: belum ada rencana, rencana diajukan, aksi ditolak, rencana dijalankan, rencana lanjutan, target mustahil, data berubah, rencana melanggar aturan, jatah rencana habis, jatah pertanyaan habis, Gemini gagal tetap, Gemini gagal sementara, usaha kosong, perkiraan lewat, target lewat, target selesai, 50 baris data, nominal Rp10.000.000.000, kas minus, memuat, dan agen berjalan.
- Server mati, jawaban 502, dan sesi habis dibuat dengan memutus atau mengganti jawaban API di browser.
- Skrip mengukur teks terpotong, elemen bertumpuk, geser ke samping, kontras, ukuran sentuh, label, urutan judul, dan bagian yang tertutup menu bawah. Hasilnya dilihat lagi lewat screenshot.
- Screenshot disimpan di luar repo. Nama di kolom bukti adalah nama berkasnya, tanpa akhiran lebar.

Jumlah: 1 Kritis, 11 Sedang, dan 11 Ringan. Selesai: 1 Kritis, 11 Sedang, dan 7 Ringan.

Tingkat: **Kritis** menghentikan pemilik atau menampilkan keadaan yang salah. **Sedang** membingungkan atau melanggar aturan tampilan. **Ringan** mengganggu, tetapi tujuannya tetap tercapai.

## Temuan

| No | Layar | Lebar | Masalah | Tingkat | Bukti | Status |
| -- | ----- | ----- | ------- | ------- | ----- | ------ |
| 1 | Rencana, Gemini gagal | Semua | Setelah kegagalan tetap (misalnya jatah harian atau permintaan ditolak), tombol "Coba lagi" mati tanpa penjelasan. Setelah halaman dimuat ulang tombolnya tetap mati, jadi pemilik tidak bisa meminta rencana lagi sampai datanya diubah | Kritis | `sebelum/alur/gemini-gagal`; 7 dari 7 ukuran tetap mati setelah dimuat ulang | Selesai. 7 dari 7 ukuran bisa dicoba lagi setelah dimuat ulang, dan ada penjelasan di bawah pesannya |
| 2 | Halaman awal | Semua | Contoh rencana hanya memuat dua aksi dengan sisa Rp1.000.000, sedangkan demo biasanya mengusulkan tiga aksi dengan sisa Rp6.000.000 | Sedang | `sebelum/alur/awal` | Selesai. Tiga aksi, sisa Rp6.000.000, tanpa tindakan −Rp12.000.000, hanya kas pasti −Rp20.000.000, dan grafiknya sama dengan demo |
| 3 | Kas harian, target mustahil | Semua | Bilah atas menulis −Rp72.000.000 (kas terbaik yang mungkin), sedangkan grafik dan kalender di bawahnya menulis −Rp102.000.000 untuk tanggal yang sama | Sedang | `sebelum/awal/mustahil/kas` | Selesai. Bilah, grafik, dan kalender sama-sama −Rp102.000.000. Ringkasan tetap menyebut "Kas terbaik yang mungkin" |
| 4 | Rencana, melanggar aturan | Semua | Rencana yang tidak bisa dipakai lagi tetap menulis "Jumlah kas" Rp46.000.000, sedangkan halaman lain menulis Rp28.000.000 | Sedang | `sebelum/awal2/melanggar/rencana` | Selesai. Baris jumlah tidak ditampilkan lagi |
| 5 | Ringkasan, rencana diajukan | 360, 390 | Tombol "Putuskan aksi" berada 233 sampai 332 px di bawah layar pertama. Dengan 5 sampai 10 aksi, tombolnya juga tidak terlihat di 1280 px | Sedang | `sebelum/awal/diajukan/ringkasan`, `sebelum/awal2/ekstrem-50/ringkasan` | Selesai untuk nama biasa. Dengan nama 60 karakter dan nominal Rp10 miliar, tombolnya masih 22 sampai 109 px di bawah layar pertama di HP |
| 6 | Ringkasan, perkiraan lewat | 360, 390 | Kartu "Sudah terjadi?" mendorong angka kas ke bawah layar pertama | Sedang | `sebelum/awal3/lewat/ringkasan` | Selesai. Angka kas terlihat di layar pertama. Kartu "Sudah terjadi?" tampil sesudahnya, sebelum "Langkah berikutnya" |
| 7 | Rencana, aksi ditolak | Semua | Aksi lain hanya punya tombol "Tolak" tanpa "Setuju" dan tanpa alasan. Di HP, tombol "Susun rencana baru" baru terlihat di akhir halaman | Sedang | `sebelum/awal/ditolak/rencana` | Selesai. Ada penjelasan di atas daftar aksi |
| 8 | Langkah agen, Gemini gagal | Semua | Langkah "Layanan AI tidak memberi jawaban" dan "Agen berhenti" diberi centang hijau, sama seperti langkah yang berhasil | Sedang | `sebelum/alur/gemini-gagal` | Selesai. Langkah gagal memakai tanda seru oranye |
| 9 | Tombol Tolak dan Hapus | Semua | Kontras tulisan oranye turun menjadi 3,60:1 saat tombol disorot atau baru ditekan | Sedang | `sebelum/alur/hapus-salah`, `sebelum/alur/tolak-kosong` | Selesai. 6,08:1 saat disorot |
| 10 | Kalender kas harian | Semua | Tombol tanggal setinggi 40 px, dan selebar 41 px mulai 1024 px, di bawah batas sentuh 44 px | Sedang | `sebelum/awal/diajukan/kas` | Selesai. Minimal 44,2 x 44 px di semua ukuran |
| 11 | Rencana, layar pendek | 200% | Bilah "Jalankan rencana" dan menu bawah menempel bersama dan menutup 148 dari 400 px tinggi layar selama aksi dibaca | Sedang | `sebelum/alur/tolak-layar-1280z200` | Selesai. Bilahnya tidak menempel di layar yang pendek |
| 12 | Ringkasan, kas minus | Semua | "Kas hari ini" yang minus berwarna putih, sedangkan angka minus lain berwarna oranye | Ringan | `sebelum/awal2/kas-minus/ringkasan` | Selesai |
| 13 | Menu bawah | 360 | Huruf 11,88 px | Ringan | `sebelum/awal/baru/ringkasan-360` | Selesai. 12 px |
| 14 | Ringkasan, Catatan, Tanya KaZ | Semua | Tingkat judul meloncat (h1 ke h3, h2 ke h4, h3 ke h5), jadi daftar judul di pembaca layar tidak urut | Ringan | `sebelum/awal2/jatah/ringkasan`, `sebelum/alur/bayar`, `sebelum/alur/chat-aturan` | Selesai |
| 15 | Ringkasan, nama 60 karakter | 360, 390 | Nama di "Langkah berikutnya" terjepit menjadi enam baris di samping nominal | Ringan | `sebelum/awal2/ekstrem-rencana/ringkasan` | Selesai. Nominal turun ke baris berikutnya |
| 16 | CSS | Semua | Satu aturan `.result-others dd` tertulis dua kali. Tidak ada kelas, variabel, animasi, atau ekspor yang tidak terpakai | Ringan | Pemeriksaan skrip | Selesai |
| 17 | Memuat | Semua | Halaman "Membuka catatan kas" belum punya judul h1 | Ringan | `sebelum/alur/memuat` | Selesai. Judulnya hanya untuk pembaca layar |
| 18 | Semua halaman dashboard | Semua | Judul tab browser selalu "KaZ", jadi riwayat tombol kembali tidak menyebut halamannya | Ringan | Hasil skrip navigasi | Belum. Tambahan kecil, bukan perbaikan tata letak |
| 19 | Dashboard, server mati | Semua | Pesan "Periksa koneksi internet, lalu coba lagi" di atas halaman tidak disertai tombol. Pemilik harus mengulang aksinya atau memuat ulang halaman | Ringan | `sebelum/alur/server-mati-setuju` | Belum. Perlu memutuskan tindakan tombolnya |
| 20 | Ringkasan, server mati | Semua | Jika permintaan rencana gagal terkirim, "Langkah berikutnya" menampilkan kesalahannya, walaupun masih ada aksi yang menunggu keputusan | Ringan | `sebelum/alur/server-mati-tanya` | Selesai |
| 21 | Rencana, Gemini gagal | Semua | Pesannya teknis: "Gemini menolak permintaan (400). Langkah yang selesai sudah tersimpan: 0." Kalimat ini dibuat backend | Ringan | `sebelum/alur/gemini-gagal` | Belum. Perlu mengubah backend |
| 22 | Semua isian tanggal | Semua | Format tanggal mengikuti bahasa browser, misalnya mm/dd/yyyy di Chrome berbahasa Inggris | Ringan | `sebelum/alur/form-usaha` | Belum. Diatur browser |
| 23 | Semua halaman | Semua | Server tidak mengirim aturan cache untuk `index.html`, jadi browser bisa tetap memakai tampilan lama setelah versi baru dipasang. Ini terjadi di Chrome uji saat build diganti | Sedang | Header `/` hanya berisi `ETag` dan `Last-Modified` | Selesai, setelah perubahan backend disetujui. Di Chrome dengan cache aktif, versi baru langsung tampil. Backend lama masih menampilkan versi lama pada uji yang sama |

## Yang diperiksa dan tidak bermasalah

- Tidak ada geser ke samping, teks terpotong, atau elemen bertumpuk di semua lebar, termasuk nama 60 karakter, nominal Rp10.000.000.000, 50 baris data, dan pertanyaan 300 karakter. Gambar contoh di halaman awal sengaja memudar di bagian bawah.
- Bagian terbawah setiap halaman tidak tertutup menu bawah.
- Klik ganda sungguhan (jeda 0, 40, dan 120 ms) pada Susun rencana, Setuju, Jalankan rencana, Sudah dibayar, dan Buat usaha hanya mengirim satu permintaan.
- Tombol kembali dan muat ulang tetap di halaman yang benar, juga saat agen berjalan.
- Semua elemen yang bisa dipilih dengan Tab punya garis fokus dan tidak tertutup, di 390 dan 1280 px.
- Semua isian punya label. Kontras teks lain minimal 4,5:1.
- Sesi habis dan token rusak kembali ke halaman awal dengan pesan yang jelas.

## Pemeriksaan ulang

- Semua keadaan, alur, dan ukuran diulang pada build akhir dengan cache browser dimatikan. Tidak ada geser ke samping, teks terpotong, elemen bertumpuk, kontras kurang, atau ukuran sentuh kurang yang baru.
- 524 test lulus, 0 gagal, dan 4 dilewati karena memakai Gemini asli. Lint dan build lolos tanpa peringatan.
- Alur demo lengkap (rencana, tolak, rencana baru, setujui, jalankan, balasan, rencana lanjutan) selesai di 390 dan 1280 px dengan LLM palsu.
- Gemini asli dipakai satu kali di 390 px. Dua rencana selesai. Rencana lanjutan tidak sempat dibuat karena batas 3 jalan agen sudah habis: usulan aturan ikut dihitung sebagai satu jalan.

## Belum diperiksa

- HP sungguhan. Keyboard HP hanya ditiru dengan memendekkan layar.
- Pembaca layar sungguhan. Yang diperiksa hanya label, urutan judul, dan fokus.
- Pesan batas pembuatan demo dan usaha dari server. Yang diuji hanya jawaban 429 kosong.

## Audit ulang, 2 Januari 2027

Setelah perbaikan formulir dan interaksi halaman awal. Temuannya diperbaiki pada hari yang sama. Build Production, data fiktif, LLM palsu, Chrome.

Yang baru diperiksa dibanding audit pertama: tinggi layar HP dengan bilah browser terbuka (360x640, 390x664, 412x732), lebar 320, 900, dan 2560 px, HP mendatar, fokus setelah Batal, tombol Keluar, dan usaha baru tanpa catatan.

Jumlah: 1 Kritis, 5 Sedang, dan 5 Ringan. Selesai 9, sebagian 2 (nomor 26 dan 33). Nomor 34 ditemukan pengguna.

| No | Layar | Lebar | Masalah | Tingkat | Bukti | Status |
| -- | ----- | ----- | ------- | ------- | ----- | ------ |
| 24 | Ringkasan, usaha baru tanpa catatan | Semua | Sesudah "Susun rencana", kas tertulis cukup Rp20.000.000, tetapi "Langkah berikutnya" menulis "Agen belum menemukan aksi yang membuat target tercapai". Teks itu dipakai untuk semua rencana tanpa aksi (`NextStep.tsx:38`). Halaman Rencana kosong tanpa penjelasan | Kritis | `u2-pendek/kosong-rencana`, rencana kosong dari LLM palsu. Belum dicoba dengan Gemini asli | Selesai. Teksnya sekarang mengikuti hasil kas, dan halaman Rencana menjelaskan kenapa tidak ada aksi |
| 25 | Menu, semua halaman | Semua | "Keluar" langsung menutup sesi tanpa bertanya. Di HP letaknya tepat di sebelah "Catatan". Sesi demo tidak bisa dibuka lagi, dan usaha hanya bisa dibuka dengan kode akses | Sedang | `u2-pendek/keluar-demo` | Selesai. Ada konfirmasi yang menyebut akibatnya. Escape atau "Batal" mengembalikan fokus ke "Keluar" |
| 26 | Rencana dan Ringkasan, tinggi HP sebenarnya | 360, 390 | Di Rencana, bilah "Jalankan rencana" yang belum aktif dan menu bawah menutup 165 dari 664 px. Tombol "Setuju" pertama 236 px di bawah bagian yang terlihat (351 px di 360x640). Di Ringkasan, "Putuskan aksi" 52 sampai 108 px di bawah layar pertama | Sedang | `u2-pendek/rencana-390x664`, `u2-pendek/ringkasan-390x664` | Sebagian. "Putuskan aksi" sekarang terlihat di layar pertama. Bilah di HP pendek baru menempel setelah semua aksi disetujui. Judul aksi pertama terlihat di 390x664 dan 412x732, tetapi tombol "Setuju" pertama masih 176 px di bawah layar di 390x664 (272 px di 360x640) |
| 27 | Ringkasan, usaha baru tanpa catatan | Semua | Langkah pertama yang disarankan adalah "Susun rencana", padahal belum ada invoice, PO, atau kas. Ringkasan tidak menautkan ke Catatan, dan satu jatah jalan agen terpakai percuma | Sedang | `u2-layarB/nyata-kosong/ringkasan` | Selesai. Tombolnya "Isi catatan" dan membuka halaman Catatan |
| 28 | Ringkasan dan Rencana, target mustahil | Semua | Sarannya mengganti tanggal atau batas minimum, tetapi tombol utamanya "Buka rencana" menuju halaman tanpa aksi. Teks sarannya juga berada di luar kartu dan tidak sejajar dengan isi kartu lain | Sedang | `u2-layarA/mustahil/rencana`, `u2-layarA/mustahil/ringkasan` | Selesai. Saran ada di dalam kartu dengan tombol "Ubah target". Di demo tombolnya "Buka catatan", karena targetnya tetap |
| 29 | Halaman awal, form ditutup | Semua | Setelah "Batal", fokus keyboard hilang dan Tab berikutnya melompat ke penggeser hari, bukan kembali ke tombol yang membuka form | Ringan | Hasil skrip fokus | Selesai. Fokus kembali ke tombol yang membuka form |
| 30 | Rencana, aksi ditolak | 360, 390 | "Susun rencana baru" tetap di akhir halaman. Penjelasan di atas hanya menyebut namanya, tidak menautkannya | Ringan | `u2-layarA/ditolak/rencana` | Selesai. Tombolnya juga ada di penjelasan di atas daftar aksi |
| 31 | Kartu "Sudah terjadi?" | 360, 390 | "Hapus" turun ke baris sendiri dan menjorok 8 px dari tombol di atasnya | Ringan | `u2-layarB/lewat/ringkasan` | Selesai. Sejajar dengan tombol di atasnya |
| 32 | Rencana | Semua | Arti label "Opsional" baru dijelaskan sesudah aksi terakhir | Ringan | `u2-layarA/diajukan/rencana` | Selesai. Dijelaskan sebelum aksi pertama |
| 33 | Kalender kas harian | 320 | Tombol tanggal 38 x 44 px, di bawah batas 44 px. Di 360 px ke atas sudah cukup | Ringan | Hasil skrip ukur | Sebagian. Sekarang 42 x 44 px, memakai seluruh lebar kartu. Tujuh kolom selebar 44 px tidak muat di dalam kartu pada layar 320 px |
| 34 | Kartu kas utama, halaman awal dan Ringkasan | Semua | Saat angka bergerak dari −Rp12.000.000, ukuran hurufnya dihitung dari hasil akhir sehingga angkanya keluar dari kartu. Kartunya juga sudah hijau dan tertulis "cukup" selama kas masih minus | Sedang | Temuan pengguna | Selesai. Ukuran, warna, judul, dan kalimatnya mengikuti angka. Diukur di setiap bingkai animasi di 320, 390, 480, 768, dan 1280 px |

Temuan lama yang masih terbuka: 18, 19, 21, dan 22. Tidak ada perbaikan lama yang rusak lagi.

Yang tidak bermasalah: 19 keadaan di 4 halaman dan 7 ukuran tanpa geser ke samping, teks terpotong, kontras kurang, atau tombol terlalu kecil. 17 formulir rapi di 390 dan 1280 px. Demo lengkap selesai di 390 dan 1280 px tanpa galat konsol. Klik ganda hanya mengirim satu permintaan.

Sesudah perbaikan: 19 keadaan di 7 ukuran dipindai lagi tanpa temuan baru, demo lengkap selesai di 390 dan 1280 px dengan LLM palsu, dan tidak ada galat konsol. Backend tidak diubah, jadi test backend tidak diulang.

Belum diperiksa: HP sungguhan, browser selain Chrome, pembaca layar, mode kontras tinggi Windows (tiruannya tidak berjalan di Chrome uji), dan Gemini asli.
