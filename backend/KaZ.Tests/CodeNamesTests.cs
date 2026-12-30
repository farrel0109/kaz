using KaZ.Api.Models;
using KaZ.Api.Services.Agent;

namespace KaZ.Tests;

public class CodeNamesTests
{
    private readonly AgentContext _context;

    public CodeNamesTests()
    {
        var context = AgentTestData.Context();
        Customer[] others =
        [
            new() { Id = new Guid("ffffffff-ffff-ffff-ffff-fffffffffff1"), Name = "Toko Jaya Abadi" },
            new() { Id = new Guid("ffffffff-ffff-ffff-ffff-fffffffffff2"), Name = "Warung Jaya 25" }
        ];
        _context = context with { Customers = [.. context.Customers, .. others] };
    }

    [Theory]
    [InlineData("Toko Jaya Abadi belum bayar", "PELANGGAN_3 belum bayar")]
    [InlineData("bu abadi baru bisa bayar tanggal 25", "bu PELANGGAN_3 baru bisa bayar tanggal 25")]
    [InlineData("warung jaya 25 tutup", "PELANGGAN_4 tutup")]
    [InlineData("jaya sedang sulit", "NAMA_DISAMARKAN sedang sulit")]
    [InlineData("toko kejayaan", "toko kejayaan")]
    public void Nama_lengkap_dan_potongannya_disamarkan(string text, string expected) =>
        Assert.Equal(expected, new CodeNames(_context).Mask(text));

    [Fact]
    public void Kode_dikembalikan_menjadi_nama_untuk_pemilik() =>
        Assert.Equal("Tagih Toko Jaya Abadi.", new CodeNames(_context).Unmask("Tagih PELANGGAN_3."));
}
