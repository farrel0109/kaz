# Log pemakaian AI

Setiap bantuan AI dicatat di sini. Kolom peninjau diisi oleh anggota tim yang memeriksa hasilnya.

| Tanggal | Alat | Bagian yang dibantu | Ditinjau oleh |
| --- | --- | --- | --- |
| Sampai 30 Desember 2026 | Claude | Analisis handbook, brainstorming ide, rancangan awal arsitektur dan database, layout awal poster, perkiraan pertanyaan juri, jadwal kerja, dan dokumen konteks ini | |
| 30 Desember 2026 | Claude | Memasang .NET SDK, membuat proyek kosong dari templat bawaan (ASP.NET Core Web API, xUnit, Vite React TypeScript), serta menguji build, test, dan run. Tidak ada kode fitur yang ditulis | |
| 30 Desember 2026 | Claude | Mengatur Claude Code agar tidak menambahkan baris Co-Authored-By di commit. Bantuan AI tetap dicatat di dokumen ini | |
| 30 Desember 2026 | Claude | Menulis kode tahap 1 kelompok A: pemasangan EF Core, kelas `Business`, `AppDbContext` (snake_case, `numeric(18,2)`, filter `business_id`), pembacaan `business_id` dari token, dan 4 unit test | |
| 30 Desember 2026 | Claude | Menulis kode tahap 1 kelompok B: kelas `Customer`, `Supplier`, `Invoice`, `PurchaseOrder` (dengan `is_shipped`), relasi dan batasan nominal, serta test-nya | |
| 30 Desember 2026 | Claude | Menulis kode tahap 1 kelompok C: kelas `CashEntry` dan `CashGoal` beserta batasan nominal dan test-nya, memasang `dotnet-ef` di repo, serta membuat dan menjalankan migration `InitialSchema` | |
| 30 Desember 2026 | Claude | Menulis kode tahap 1 kelompok D: data dummy skenario acuan, perintah `seed-demo`, dan 3 unit test | |
| 30 Desember 2026 | Claude | Menulis kode tahap 1 kelompok E: endpoint GET invoice, PO, dan kas (Controller, Service, Repository), token demo khusus Development, unit test, dan uji langsung ke database lokal | |
| 30 Desember 2026 | Claude | Mengubah aturan hapus data induk menjadi Restrict lewat migration `RestrictParentDelete`, beserta test-nya | |
| 30 Desember 2026 | Claude | Menulis kode tahap 2: mesin kas (proyeksi harian, simulasi tiga aksi, peringatan), endpoint proyeksi dan simulasi, 19 unit test, serta tinjauan kode | |
| 30 Desember 2026 | Claude | Menulis kode tahap 3A: tabel agen dan migration, klien Gemini, enam tool, putaran agen, aturan pemilik, endpoint, test dengan LLM palsu, serta tinjauan kode. Gemini asli belum dijalankan | |
| 30 Desember 2026 | Claude | Memperbaiki agen: larangan aksi yang sudah ditolak, penyamaran potongan nama, dan waktu tunggu batas pemakaian Gemini, beserta test-nya | |
| 30 Desember 2026 | Claude | Menjalankan tiga uji agen dengan Gemini asli dan menulis docs/uji-agen.md. Ketiganya gagal karena layanan Gemini timeout atau menjawab 503 | |
| 30 Desember 2026 | Claude | Menambah batas waktu total, model cadangan, dan catatan model per langkah, lalu menguji pilihan model dan tiga kasus dengan Gemini asli. Dua dari tiga kasus lolos | |
| 30 Desember 2026 | Claude | Menambah saran dan batas akhir pada simulasi, memilih model cadangan, lalu menjalankan 9 percobaan Gemini asli. Enam dari sembilan berhasil, kasus Toko Y gagal. Sesudahnya tinjauan kode menemukan dan memperbaiki penyebabnya, belum diuji ulang | |
| 30 Desember 2026 | Claude | Menampilkan pengaruh setiap aksi di simulasi dan menolak rencana yang memuat aksi berpengaruh Rp0, beserta test-nya | |
| 30 Desember 2026 | Claude | Menjalankan 9 percobaan Gemini asli untuk commit ceb9152 (9 dari 9 berhasil), mencatat log di docs/uji-agen.md, dan meninjau kode | |
| 30 Desember 2026 | Claude | Memindahkan kalimat status kas ke kode, menandai aksi opsional, menjalankan agen di latar belakang, sesi demo per pengunjung, dan endpoint halaman utama, beserta test-nya | |
| 30 Desember 2026 | Claude | Membuat halaman utama tahap 3B (React) dan memeriksanya di 390 px dan 1280 px, dengan keyboard, dan dengan Gemini asli | |
| 30 Desember 2026 | Claude | Mengganti alasan bebas dari LLM dengan kode alasan yang diperiksa ke data, melindungi PO barang terlaris, menambah test, lalu menjalankan 9 percobaan Gemini asli untuk commit 082f511 (9 dari 9 berhasil) | |
| 30 Desember 2026 | Claude | Menulis kode tahap 4: persetujuan per aksi, eksekutor ke kotak uji, migration `ApprovalsAndMessages`, tombol Setuju dan Jalankan rencana, beserta test-nya, lalu memeriksa alurnya di halaman dan lewat API langsung | |
| 30 Desember 2026 | Claude | Menyusun draf `docs/keputusan.md`. Belum ditinjau dan belum disetujui tim | |
| 30 Desember 2026 | Claude | Menulis pembersihan sesi demo, batas sesi per IP, batas jalan agen per sesi dan per hari, pemulihan run yang terputus, health check, migration `AgentUsage`, Dockerfile, GitHub Actions, dan `docs/deploy.md`, beserta test-nya | |
| 30 Desember 2026 | Claude | Menjalankan skenario demo 3 kali dengan Gemini asli untuk commit c669540 (2 dari 3 selesai) dan mencatat log di docs/uji-agen.md | |
| 30 Desember 2026 | Claude | Menulis balasan pelanggan, janji bayar, dan rencana lanjutan: `ReplyService`, `PromiseProposer`, migration `InboundMessages`, `CustomerReply.tsx`, beserta 10 test. Menjalankan skenario demo lengkap 1 kali dengan Gemini asli dan mencatat log di docs/uji-agen.md | |
| 30 Desember 2026 | Claude | Menjalankan skenario demo lengkap 3 kali lagi dengan Gemini asli untuk commit 4badb52 (3 dari 3 selesai) dan mencatat log di docs/uji-agen.md | |
| 30 Desember 2026 | Claude | Menulis fitur pendukung di branch `fitur-data`: form invoice, PO, dan perkiraan kas, tombol "Sudah dibayar", dan tombol "Buka di WhatsApp", beserta 41 test. Memeriksa alurnya di browser dengan 4 kali jalan agen memakai Gemini asli. Memperbarui batas AI di `CLAUDE.md` sesuai jawaban panitia yang disampaikan tim | |
| 30 Desember 2026 | Claude | Mengubah seluruh tampilan frontend menjadi dashboard gelap menurut contoh gambar dari tim: grafik kas harian, kalender dengan rincian per hari, navigasi bagian, dan halaman awal. Grafik memakai endpoint proyeksi dan simulasi yang sudah ada, tanpa perubahan backend. Memeriksa halaman di 390, 820, 1024, dan 1440 px, kontras teks, dan alur menyetujui, menjalankan rencana, serta mencatat pembayaran, dengan 1 kali jalan agen memakai Gemini asli. Logika di `cashDays.ts` belum punya test otomatis | |
| 30 Desember 2026 | Claude | Memasang font Outfit (paket `@fontsource-variable/outfit`, lisensi OFL) dan memakainya di seluruh halaman, lalu memeriksa tata letak di 320, 390, 820, dan 1440 px. Menambah teks lisensinya ke hasil build, mengukur kontras semua teks, dan memperbaiki satu warna di kalender yang kurang dari 4,5:1 | |
| 30 Desember 2026 | Claude | Menulis prototipe pemeriksaan ulang otomatis di branch `ai/pemicu-agen`: agen berjalan sendiri setelah data berubah, hanya jika kode menghitung bahwa rencana baru diperlukan. Termasuk 25 test, perubahan halaman, dan 3 percobaan Gemini asli (3 dari 3 berhasil) di docs/uji-agen.md. **Mengubah logika inti**, jadi tidak boleh masuk `main` sebelum ada izin panitia atau ditulis tim | |

## File yang ditulis Claude

Sampai balasan pelanggan dibuat, **seluruh kode fitur di `backend` dan `frontend` ditulis Claude** atas permintaan tim. Tim memberi keputusan, aturan produk, dan persetujuan. Kolom peninjau di atas masih kosong, jadi belum ada kode yang tercatat sudah ditinjau tim.

### Logika inti

File ini menentukan perilaku agen, hitungan uang, dan kendali manusia. Tinjau bagian ini lebih dulu.

| File di `backend/KaZ.Api` | Isi |
| --- | --- |
| `Services/CashEngine.cs` | Proyeksi dan simulasi kas |
| `Services/Agent/PlanPolicy.cs` | Aturan rencana yang boleh diajukan |
| `Services/Agent/AgentRunner.cs` | Putaran agen, batas tool, dan instruksi untuk LLM |
| `Services/Agent/AgentTools.cs` | Tool yang bisa dipanggil agen |
| `Services/Agent/ActionReasons.cs` | Kode alasan dan pemeriksaannya |
| `Services/Agent/RuleProposer.cs` | Usulan aturan dari penolakan |
| `Services/Agent/AgentService.cs` | Mulai run, simpan rencana, penolakan, dan batas pemakaian |
| `Services/Agent/CodeNames.cs` | Penyamaran nama sebelum dikirim ke LLM |
| `Services/ApprovalService.cs` | Persetujuan dan eksekutor |
| `Services/Agent/PromiseProposer.cs` | Usulan tanggal janji dari balasan pelanggan |
| `Services/ReplyService.cs` | Konfirmasi janji bayar dan rencana lanjutan |
| `Services/ActionContent.cs` | Isi pesan dan hash persetujuan |
| `Repositories/AgentRepository.cs` | Penguncian run, versi rencana, dan hitungan harian |
| `Repositories/ApprovalRepository.cs` | Penguncian rencana saat disetujui dan dijalankan |
| `Data/AppDbContext.cs` | Pemisahan data usaha dan batasan database |
| `Data/CurrentBusiness.cs` | `business_id` dari token |
| `Data/JobBusiness.cs` | `business_id` untuk proses latar belakang |

**Prototipe di branch `ai/pemicu-agen`.** Logika inti yang ditulis atau diubah Claude untuk pemeriksaan ulang otomatis:

| File di `backend/KaZ.Api` | Isi |
| --- | --- |
| `Services/Agent/Recheck.cs` (baru) | Antrean 5 detik, penggabungan perubahan, dan penundaan selama agen berjalan |
| `Services/Agent/AgentService.cs` | `RecheckAsync` dan `ProjectAsync`: keputusan apakah agen perlu berjalan, serta pemeriksaan jatah |
| `Repositories/AgentRepository.cs` | Kueri aksi yang diajukan, keputusan pemilik yang belum selesai, dan hitungan harian |
| `Services/Agent/AgentRunner.cs` | Satu kalimat instruksi LLM untuk trigger `DataChanged` |
| `Services/Agent/StepSummary.cs` | Kalimat penyebab pemeriksaan ulang |
| `Models/AgentRun.cs` | Trigger `DataChanged` |
| `Services/DashboardService.cs` | Peringatan jatah habis dan pemberitahuan persetujuan lama tidak berlaku |
| `Services/DataEntryService.cs`, `Services/PaymentService.cs` | Memberi tahu antrean setelah data tersimpan |

### Pendukung

- **Backend:** `Program.cs`, `appsettings.json`, semua file lain di `Contracts`, `Controllers`, `Data` (termasuk `Migrations`), `Models`, `Repositories`, dan `Services`
- **Data dari pemilik:** `Services/DataEntryService.cs`, `Services/PaymentService.cs`, `Repositories/DataEntryRepository.cs`, dan `Repositories/PaymentRepository.cs`. `PaymentService` mencatat kas nyata, jadi tetap wajib dipahami tim
- **Test:** semua file di `backend/KaZ.Tests`, kecuali `UnitTest1.cs`
- **Frontend:** semua file di `frontend/src`, `frontend/index.html`, dan `frontend/vite.config.ts`
- **Lainnya:** `Dockerfile`, `.dockerignore`, `.github/workflows/ci.yml`, `CLAUDE.md`, dan dokumen di `docs`

### Bukan tulisan Claude

Berasal dari templat bawaan: `WeatherForecast.cs`, `WeatherForecastController.cs`, `UnitTest1.cs`, `KaZ.Api.http`, `launchSettings.json`, `.gitignore`, `frontend/README.md`, serta pengaturan TypeScript dan oxlint. Font Outfit dan `frontend/public/outfit-LICENSE.txt` berasal dari The Outfit Project Authors. File proyek dan `package.json` juga dari templat, dengan paket yang ditambahkan Claude.
