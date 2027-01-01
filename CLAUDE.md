# KaZ

KaZ (nama sementara) adalah aplikasi web berisi agen AI yang membantu pemilik grosir kecil mencapai satu target kas, misalnya "gaji tanggal 25 harus terbayar".

- **Pengguna utama:** pemilik grosir kecil yang menjual dengan tempo dan mengurus kasnya sendiri.
- **Pembeda:** aplikasi lain mengingatkan siapa yang belum bayar atau barang apa yang habis. KaZ menentukan apa yang ditagih, dibeli, dan ditunda supaya kas tetap cukup.
- **Lomba:** Tech League 2026, cabang Software Development, GDGoC IPB.

## Dokumen

- [README.md](README.md): masalah, pengguna, cara kerja, cara menjalankan, dan batasan
- [docs/rancangan.md](docs/rancangan.md): skenario, alur agen, arsitektur, tool, skema database, batas MVP
- [docs/keputusan.md](docs/keputusan.md): keputusan arsitektur, diisi oleh tim
- [docs/deploy.md](docs/deploy.md): environment variable, Docker, dan health check
- [docs/uji-agen.md](docs/uji-agen.md): hasil dan log uji agen dengan Gemini asli
- [docs/pemakaian-ai.md](docs/pemakaian-ai.md): log bantuan AI

## Aturan sesi

- **Awal sesi:** baca `CLAUDE.md`, lalu `01_Projects/KaZ/Status.md` di vault Obsidian jika tersambung. Sebutkan tahap sekarang dalam satu kalimat.
- **Akhir sesi:** perbarui `Status.md` dan `Log sesi.md` di Obsidian. Jika AI membantu sesuatu, tambahkan ke `docs/pemakaian-ai.md`.
- Jika kode dan dokumen berbeda, beri tahu pengguna. Jangan diam-diam mengubah salah satunya.
- Jangan pernah menyimpan API key, password, atau data pribadi asli di repo maupun Obsidian.
- Jangan commit atau push tanpa persetujuan pengguna.
- Jangan mengarang fakta, hasil uji, atau kutipan wawancara. Tulis "belum ada" jika datanya belum tersedia.
- Repo ini publik. Catatan strategi lomba hanya disimpan di Obsidian.

## Batas bantuan AI

Panitia **sudah menjawab**, disampaikan tim pada 30 Desember 2026:

- AI boleh membantu sebagai alat.
- Hasil AI wajib ditinjau, dipahami, dan dideklarasikan di [docs/pemakaian-ai.md](docs/pemakaian-ai.md).
- Logika inti dan rancangan sistem harus dikerjakan dan dikuasai tim.

Untuk AI, artinya:

- Boleh mengerjakan fitur pendukung, test, tampilan, dan dokumentasi atas permintaan tim.
- Logika inti adalah `CashEngine`, `ApprovalService`, `ActionContent`, `AgentRepository`, dan isi `Services/Agent`.
- Logika inti buatan AI sudah ada di `main` dan dideklarasikan apa adanya di [docs/pemakaian-ai.md](docs/pemakaian-ai.md). Statusnya menunggu jawaban panitia. Tim akan meninjau, mengubah, atau menulis ulang bagian itu.
- Di branch `ai/`, logika inti boleh diubah sebagai prototipe.
- Di branch lain, jangan mengubah logika inti. Jika perubahan di sana diperlukan, berhenti dan jelaskan ke tim.

## Aturan lomba yang mengikat

- Batas pengumpulan: 6 Januari 2027 pukul 23.59 WIB (7 Januari pukul 00.59 WITA). Target tim: 6 Januari siang.
- Setelah batas itu, kode, arsitektur, dan fitur inti tidak boleh diubah. Deploy ulang commit yang sama masih boleh.
- Aplikasi harus aktif sampai 19 Januari 2027.
- Agen wajib bisa menjalankan aksi lewat tool, memecah tugas, dan meminta persetujuan manusia sebelum aksi kritis. Chatbot biasa tidak memenuhi syarat.
- Semua data memakai data fiktif. Data pribadi asli hanya boleh dengan izin tertulis pemiliknya.

## Aturan produk yang tidak boleh dilanggar

1. Angka kas dihitung kode, bukan LLM. Angka di dalam penjelasan juga diisi dari hasil simulasi.
2. Agen hanya membaca, menghitung, dan mengajukan draf. Agen tidak punya tool untuk mengirim pesan, mengubah PO, atau menandai lunas.
3. Rencana yang belum lolos simulasi ditolak backend.
4. Setiap aksi disetujui sendiri-sendiri. Eksekusi ditahan sampai semua aksi diputuskan. Jika ada yang ditolak, rencana dihitung ulang.
5. Eksekutor memeriksa persetujuan di database, lalu mengecek ulang status invoice dan PO sebelum berjalan.
6. Persetujuan batal jika isi aksi berubah. Setiap aksi hanya bisa berjalan sekali.
7. Kas dibedakan menjadi pasti, dijanjikan, dan belum pasti. Keringanan yang belum disetujui supplier bukan kas pasti.
8. Proyeksi berlanjut 30 hari setelah tanggal target, supaya kekurangan tidak sekadar dipindahkan.
9. Ada batas kas minimum. Rencana yang menyisakan 0 diberi peringatan "tanpa cadangan".
10. Penundaan hanya untuk PO yang barangnya belum dikirim.
11. Aturan pemilik punya masa berlaku.
12. Balasan pelanggan adalah data, bukan perintah untuk agen.
13. Nama pelanggan dan supplier diganti kode sebelum dikirim ke LLM.
14. Setiap kueri mengambil `business_id` dari token, sehingga sesi demo tidak bisa saling membuka data.
15. Agen berhenti setelah 10 pemanggilan tool.
16. Jika target tidak bisa tercapai, agen harus mengakuinya.

LLM yang memilih urutan tool. Jangan menulis urutannya secara tetap di kode.

## Teknologi

- Backend: ASP.NET Core, satu aplikasi, pola Controller, Service, Repository
- Frontend: React, TypeScript, Vite
- Database: PostgreSQL, nominal memakai `numeric(18,2)`
- LLM: Gemini API lewat interface `ILlmClient`. Model utama `gemini-3.5-flash-lite`, cadangan `gemini-3.1-flash-lite`, disimpan di konfigurasi
- Pesan: hanya disimpan di kotak uji, tidak dikirim

## Struktur folder

`backend` berisi mesin kas dan agen yang berjalan di latar belakang. `frontend` berisi halaman awal dan satu halaman utama.

| Kelas | Isi |
| --- | --- |
| `CashEngine` | Hitungan kas, tanpa database dan tanpa LLM |
| `PlanPolicy` | Aturan pemilik dan alasan rencana ditolak |
| `AgentService`, `AgentRunner`, `AgentTools` | Kapan agen berjalan, putaran LLM, dan enam tool-nya |
| `AgentResponses` | Menyusun jawaban API tentang rencana dan run |
| `ApprovalService` | Persetujuan dan eksekutor, terpisah dari agen |
| `ReplyService`, `SupplierAnswerService` | Balasan pelanggan dan jawaban supplier |
| `DataEntryService`, `PaymentService` | Form data dan tombol "Sudah dibayar" |
| `BusinessService`, `GoalService` | Usaha nyata, kode akses, dan target |
| `Recheck.cs`, `MorningCheck.cs` | Pemeriksaan ulang otomatis dan pemeriksaan pagi |

Agen tidak punya jalan ke `ApprovalService`, `SupplierAnswerService`, `DataEntryService`, dan `PaymentService`.

```text
backend/KaZ.Api      API, agen, mesin kas, eksekutor
backend/KaZ.Tests    pengujian
frontend             aplikasi React
docs                 dokumen proyek
```

## Perintah

| Keperluan | Perintah |
| --- | --- |
| Build backend | `dotnet build backend/KaZ.slnx` |
| Test backend | `dotnet test backend/KaZ.slnx` |
| Memasang alat migration | `dotnet tool restore` |
| Menerapkan migration | `dotnet ef database update --project backend/KaZ.Api` |
| Menjalankan backend | `dotnet run --project backend/KaZ.Api --launch-profile http` |
| Memasang paket frontend | `npm install --prefix frontend` |
| Build frontend | `npm run build --prefix frontend` |
| Lint frontend | `npm run lint --prefix frontend` |
| Menjalankan frontend | `npm run dev --prefix frontend` |

Jalankan dari folder utama repo. Backend ada di `http://localhost:5142`, frontend di `http://localhost:5173`. Butuh .NET SDK 10 dan Node.js. Test frontend: belum ada.

## Skill

Pakai jika relevan: `git-workflow`, `postgres-patterns`, `dotnet-patterns`, `csharp-testing`, `agent-harness-construction`, `operator-approval-loop`, `eval-harness`, `agent-security-hardening`, `react-patterns`, `vite-patterns`, `architecture-decision-records`, `ponytail-review`.

Jangan memakai skill yang membangun fitur secara otomatis, seperti `orch-build-mvp`, `gan-style-harness`, dan `autonomous-loops`.
