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
