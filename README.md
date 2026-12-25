# SketchDrill

Aplikasi Windows untuk latihan menggambar bertimer, dengan penilaian otomatis. C# + WPF (.NET 10).

## Fitur

- **Akurasi garis:** referensi di kiri, kamu menggambar di kanan. Saat waktu habis keduanya ditumpuk dan dinilai.
- **Siluet:** blok bentuk objek dengan kuas atau lasso isi, lalu dibandingkan dengan siluet asli.
- **Tebak warna:** tebak warna di titik tertentu, dinilai dengan ΔE2000.
- Timer 30 detik sampai 10 menit, mode kelas 15 atau 30 menit, jeda, lewati, balik horizontal, hitam putih, riwayat nilai.
- Sumber gambar: folder (subfolder jadi kategori), seret berkas, tempel (Ctrl+V), atau Pixabay.

## Menjalankan

Butuh Windows 10/11 64-bit dan [.NET 10 SDK](https://dotnet.microsoft.com/download) (gratis).

```
dotnet run --project src/SketchDrill.App
```

Membuat versi siap pakai:

```
dotnet publish src/SketchDrill.App -c Release -r win-x64 --self-contained false -o publish
```

Tes mesin penilaian:

```
dotnet run --project tests/SketchDrill.Tests
```

## Pen tablet (XP-Pen Deco V3)

1. Pasang driver XP-Pen terbaru.
2. Di pengaturan driver, aktifkan **Windows Ink**. Tanpa itu aplikasi WPF biasanya tidak menerima tekanan pena.
3. Tombol tablet bisa dipetakan ke: `Ctrl+Z` urungkan, `B` kuas, `E` penghapus, `L` lasso, `[` `]` ukuran, `Spasi` jeda, `Enter` selesai/berikutnya.

Mouse juga bisa dipakai.

## Sumber gambar

- **Pinterest:** aplikasi tidak mengambil gambar dari Pinterest secara otomatis. Simpan gambar ke folder, atau klik kanan "Salin gambar" lalu Ctrl+V di layar utama.
- **Pixabay:** daftar akun gratis, salin kunci dari https://pixabay.com/api/docs/ , tempel di aplikasi. Kunci disimpan di `%AppData%\SketchDrill`, tidak di folder proyek.

Jangan unggah gambar referensi ke repositori.

## Cara nilai dihitung

- **Garis acuan:** foto memakai deteksi tepi Canny; line art (latar putih) langsung ditipiskan menjadi garis.
- **Nilai garis:** rata-rata harmonik dari *ketepatan* (garismu yang dekat acuan) dan *kelengkapan* (acuan yang tertangkap).
- **Nilai bentuk** menyejajarkan posisi dan ukuran dulu; **nilai posisi** menumpuk apa adanya.
- **Siluet:** luas irisan dibagi luas gabungan (IoU).
- **Warna:** `100 - 2 × ΔE2000`, minimum 0.

Nilai mengukur kemiripan dengan referensi, bukan mutu artistik. Coretan acak yang rapat masih bisa mendapat sekitar 40. Foto berlatar ramai membuat garis acuan kurang rapi.

## Belum ada

- Sinkron board Pinterest lewat API resmi.
- Penilaian gesture (line of action) berbasis pose.

## Lisensi

MIT. Lihat juga [THIRD-PARTY.md](THIRD-PARTY.md).
