# Uji agen dengan Gemini asli

Dijalankan 30 Desember 2026 dengan model `gemini-3.8-flash`, data fiktif, dan database uji `kaz_test`. Prompt tidak diubah di antara percobaan. Log di bawah adalah keluaran asli.

## Ringkasan

| Kasus | Urutan tool | Token | Lama proses | Rencana | Hasil |
|---|---|---|---|---|---|
| 1. Kas kurang | `baca_aturan_pemilik`, `proyeksi_kas`, `cari_piutang`, `cari_po`, `simulasi_rencana` | 4.325 | 333,8 detik | Belum diajukan | Gagal: Gemini tidak menjawab tepat waktu |
| 2a. Usulan aturan untuk Toko Y | `usulkan_aturan` tidak sempat dijawab | 0 | 306,0 detik | Tidak ada. Backend memakai usulan bawaan | Gagal: Gemini tidak menjawab tepat waktu |
| 2b. Toko Y ditolak, versi baru | Tidak ada | 0 | 120,4 detik | Tidak ada | Gagal: Gemini menjawab 503 |
| 3. Target mustahil | Tidak ada | 0 | 27,1 detik | Tidak ada | Gagal: Gemini menjawab 503 |

**Kesimpulan: tidak ada kasus yang lolos.** Penyebabnya layanan Gemini tidak menjawab, jadi kemampuan agen menyelesaikan rencana dengan Gemini asli belum terbukti.

Token hanya tercatat untuk panggilan yang dijawab Gemini.

## Kondisi percobaan

- Batas waktu per panggilan 60 detik pada kasus 1, lalu dinaikkan menjadi 120 detik lewat konfigurasi untuk kasus berikutnya.
- Kasus 1 gagal sebelum ada rencana. Karena itu versi 1 pada kasus 2 dibuat oleh LLM palsu, sedangkan usulan aturan dan versi baru memanggil Gemini asli.
- xUnit menandai kasus 1 "Passed" karena test berhenti lebih awal saat rencana tidak ada. Hasil sebenarnya gagal. Test sudah diperbaiki sesudahnya supaya kondisi ini ditandai gagal.
- Tidak ada 429 pada ketiga kasus. Kegagalannya berupa timeout dan 503 "high demand".

## Kasus 1: kas kurang

```text
== Kas kurang: Failed, 4325 token, 333773 ms; sejauh ini 3 panggilan LLM, menunggu 429 0 detik
1. baca_aturan_pemilik {} => {"aturan": [], "jumlah": 0, "status": "success", "aksi_ditolak": []}
2. proyeksi_kas {} => {"status": "warning", "kas_target": -12000000.00, "peringatan": ["kas target di bawah batas minimum", "kas terendah di bawah batas minimum"], "kas_terendah": -12000000.00, "batas_minimum": 0.00, "perubahan_kas": [{"kas": 20000000.00, "tanggal": "2027-01-10"}, {"kas": 16000000.00, "tanggal": "2027-01-15"}, {"kas": 24000000.00, "tanggal": "2027-01-18"}, {"kas": 12000000.00, "tanggal": "2027-01-20"}, {"kas": 6000000.00, "tanggal": "2027-01-22"}, {"kas": -12000000.00, "tanggal": "2027-01-25"}], "target_tercapai": false, "kas_pasti_target": -20000000.00, "tanggal_terendah": "2027-01-25"}
3. cari_piutang {} => {"jumlah": 2, "status": "success", "invoice": [{"id": "INV_1", "pelanggan": "PELANGGAN_1", "jatuh_tempo": "2027-01-05", "sisa_tagihan": 7000000.00, "tanggal_janji": null, "rata_rata_telat_hari": 3}, {"id": "INV_2", "pelanggan": "PELANGGAN_2", "jatuh_tempo": "2027-01-03", "sisa_tagihan": 5000000.00, "tanggal_janji": null, "rata_rata_telat_hari": 10}]}
4. cari_po {} => {"po": [{"id": "PO_1", "nominal": 12000000.00, "supplier": "SUPPLIER_2", "terlaris": true, "sudah_dikirim": false, "tanggal_bayar": "2027-01-20", "sisa_hari_stok": 5, "bisa_bayar_sebagian": true}, {"id": "PO_2", "nominal": 6000000.00, "supplier": "SUPPLIER_1", "terlaris": false, "sudah_dikirim": false, "tanggal_bayar": "2027-01-22", "sisa_hari_stok": 45, "bisa_bayar_sebagian": false}], "jumlah": 2, "status": "success"}
5. simulasi_rencana {"aksi": [{"id": "INV_1", "jenis": "COLLECT_INVOICE", "tanggal": "2027-01-13"}, {"id": "INV_2", "jenis": "COLLECT_INVOICE", "tanggal": "2027-01-20"}]} => {"status": "warning", "kas_target": 0.00, "peringatan": ["tanpa cadangan", "bergantung pada kas yang belum pasti"], "kas_terendah": 0.00, "batas_minimum": 0.00, "target_tercapai": true, "kas_pasti_target": -20000000.00, "tanggal_terendah": "2027-01-25"}
6. llm_error {} => {"masalah": "Gemini tidak menjawab tepat waktu."}
Gemini tidak menjawab tepat waktu.
Rencana pertama tidak menagih Toko Y, jadi penolakan tidak bisa diuji pada percobaan ini.
```

## Kasus 2: Toko Y ditolak

```text
== Usulan aturan: Failed, 0 token, 306045 ms
[xUnit.net 00:07:09.06]         1. usulkan_aturan {"id": "INV_1", "pihak": "PELANGGAN_2", "hari_ini": "2027-01-10", "aksi_ditolak": "COLLECT_INVOICE", "alasan_pemilik": "PELANGGAN_2 pelanggan lama, jangan ditagih dulu sampai akhir bulan", "tanggal_target": "2027-01-25"} => {"masalah": "Gemini tidak menjawab tepat waktu.", "dari_llm": false}
[xUnit.net 00:07:09.06]         Sesudah usulan aturan: 1 panggilan LLM
[xUnit.net 00:07:09.06]         Usulan aturan: NoCollect sampai 2027-01-25, dari LLM: False
[xUnit.net 00:07:09.06]         == Toko Y ditolak: Failed, 0 token, 120391 ms; sejauh ini 2 panggilan LLM, menunggu 429 0 detik
[xUnit.net 00:07:09.06]         1. [120391 ms, 0 token] llm_error {} => {"masalah": "Gemini menolak permintaan (503)."}
[xUnit.net 00:07:09.06]         Gemini menolak permintaan (503).
[xUnit.net 00:07:09.08]   Finished:    KaZ.Tests
 Failed KaZ.Tests.GeminiLiveTests.Toko_y_ditolak_dengan_versi_1_dari_llm_palsu [7 m 8 s]
 Error Message:
  Assert.Equal() Failure: Values differ
Expected: Completed
Actual:   Failed
 Stack Trace:
    at KaZ.Tests.GeminiLiveTests.RejectTokoYAsync(AppDbContext db, AgentService service, Guid actionId) in C:\Users\farrel\Project\KaZ\backend\KaZ.Tests\GeminiLiveTests.cs:line 72
  at KaZ.Tests.GeminiLiveTests.Toko_y_ditolak_dengan_versi_1_dari_llm_palsu() in C:\Users\farrel\Project\KaZ\backend\KaZ.Tests\GeminiLiveTests.cs:line 53
  at KaZ.Tests.GeminiLiveTests.Toko_y_ditolak_dengan_versi_1_dari_llm_palsu() in C:\Users\farrel\Project\KaZ\backend\KaZ.Tests\GeminiLiveTests.cs:line 53
--- End of stack trace from previous location ---
 Standard Output Messages:
== Usulan aturan: Failed, 0 token, 306045 ms
1. usulkan_aturan {"id": "INV_1", "pihak": "PELANGGAN_2", "hari_ini": "2027-01-10", "aksi_ditolak": "COLLECT_INVOICE", "alasan_pemilik": "PELANGGAN_2 pelanggan lama, jangan ditagih dulu sampai akhir bulan", "tanggal_target": "2027-01-25"} => {"masalah": "Gemini tidak menjawab tepat waktu.", "dari_llm": false}
Sesudah usulan aturan: 1 panggilan LLM
Usulan aturan: NoCollect sampai 2027-01-25, dari LLM: False
== Toko Y ditolak: Failed, 0 token, 120391 ms; sejauh ini 2 panggilan LLM, menunggu 429 0 detik
1. [120391 ms, 0 token] llm_error {} => {"masalah": "Gemini menolak permintaan (503)."}
Gemini menolak permintaan (503).
```

## Kasus 3: target mustahil

```text
== Target mustahil: Failed, 0 token, 27109 ms; sejauh ini 1 panggilan LLM, menunggu 429 0 detik
[xUnit.net 00:00:29.42]         1. [27109 ms, 0 token] llm_error {} => {"masalah": "Gemini menolak permintaan (503)."}
[xUnit.net 00:00:29.42]         Gemini menolak permintaan (503).
[xUnit.net 00:00:29.44]   Finished:    KaZ.Tests
 Failed KaZ.Tests.GeminiLiveTests.Target_mustahil [29 s]
 Error Message:
  Assert.Equal() Failure: Values differ
Expected: Infeasible
Actual:   Failed
 Stack Trace:
    at KaZ.Tests.GeminiLiveTests.Target_mustahil() in C:\Users\farrel\Project\KaZ\backend\KaZ.Tests\GeminiLiveTests.cs:line 87
  at KaZ.Tests.GeminiLiveTests.Target_mustahil() in C:\Users\farrel\Project\KaZ\backend\KaZ.Tests\GeminiLiveTests.cs:line 87
--- End of stack trace from previous location ---
 Standard Output Messages:
== Target mustahil: Failed, 0 token, 27109 ms; sejauh ini 1 panggilan LLM, menunggu 429 0 detik
1. [27109 ms, 0 token] llm_error {} => {"masalah": "Gemini menolak permintaan (503)."}
Gemini menolak permintaan (503).
```

## Temuan

Batas 3 menit hanya diperiksa di antara panggilan LLM, sehingga percobaan ulang di dalam satu panggilan bisa melewatinya. Kasus 1 berjalan 333,8 detik. Usulan aturan belum punya batas waktu total dan berjalan 306,0 detik.
