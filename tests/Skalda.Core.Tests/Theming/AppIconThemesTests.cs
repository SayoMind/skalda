using Skalda.Core.Theming;

namespace Skalda.Core.Tests.Theming;

public class AppIconThemesTests
{
    private static readonly int[] RequiredIcoSizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Skalda.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Skalda.sln not found");
    }

    [Fact]
    public void AllSixSkins_AreRegisteredWithUniqueIdsAndFilenames()
    {
        Assert.Equal(6, AppIconThemes.All.Count);
        Assert.Equal(6, AppIconThemes.Specs.Count);
        Assert.Equal(
            [AppIconThemes.Paper, AppIconThemes.Walnut, AppIconThemes.Cranberry, AppIconThemes.Ochre, AppIconThemes.Moss, AppIconThemes.Slate],
            AppIconThemes.All);
        Assert.Equal(6, AppIconThemes.Specs.Select(s => s.FileName).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Theory]
    [InlineData(null, "paper")]
    [InlineData("", "paper")]
    [InlineData("   ", "paper")]
    [InlineData("unknown-skin", "paper")]
    [InlineData("PAPER", "paper")]
    [InlineData("Walnut", "walnut")]
    [InlineData(" cranberry ", "cranberry")]
    [InlineData("OCHRE", "ochre")]
    [InlineData("moss", "moss")]
    [InlineData("Slate", "slate")]
    public void Normalize_ResolvesKnownSkinsAndFallsBackToPaper(string? input, string expected)
    {
        Assert.Equal(expected, AppIconThemes.Normalize(input));
        Assert.Equal($"skalda-icon-{expected}.ico", AppIconThemes.IconFileName(input));
    }

    [Fact]
    public void AllSixIcoFilesAndDefaultSkaldaIco_ExistWithValidHeaderAndAllNineFrameSizes()
    {
        var assetsDir = Path.Combine(RepoRoot(), "src", "Skalda.UI.WinUI", "Assets");
        var filesToCheck = AppIconThemes.Specs.Select(s => s.FileName).Append("Skalda.ico").ToList();

        foreach (var fileName in filesToCheck)
        {
            var path = Path.Combine(assetsDir, fileName);
            Assert.True(File.Exists(path), $"Missing icon file: {path}");

            var bytes = File.ReadAllBytes(path);
            Assert.True(bytes.Length > 6 + 16 * RequiredIcoSizes.Length, $"{fileName} is unexpectedly small");

            using var ms = new MemoryStream(bytes);
            using var reader = new BinaryReader(ms);

            var reserved = reader.ReadUInt16();
            var type = reader.ReadUInt16();
            var count = reader.ReadUInt16();

            Assert.Equal((ushort)0, reserved);
            Assert.Equal((ushort)1, type); // 1 = ICO
            Assert.Equal((ushort)RequiredIcoSizes.Length, count);

            var foundSizes = new List<int>(count);
            for (var i = 0; i < count; i++)
            {
                int w = reader.ReadByte();
                int h = reader.ReadByte();
                _ = reader.ReadByte(); // colorCount
                _ = reader.ReadByte(); // reserved
                _ = reader.ReadUInt16(); // planes
                var bpp = reader.ReadUInt16();
                var dataSize = reader.ReadUInt32();
                var dataOffset = reader.ReadUInt32();

                if (w == 0) w = 256;
                if (h == 0) h = 256;
                Assert.Equal(w, h);
                Assert.Equal((ushort)32, bpp);
                Assert.True(dataSize > 32, $"{fileName} frame {w}px has invalid size {dataSize}");
                Assert.True(dataOffset + dataSize <= (uint)bytes.Length, $"{fileName} frame {w}px overflows file bounds");

                // Verify PNG signature at dataOffset
                Assert.Equal(0x89, bytes[dataOffset + 0]);
                Assert.Equal((byte)'P', bytes[dataOffset + 1]);
                Assert.Equal((byte)'N', bytes[dataOffset + 2]);
                Assert.Equal((byte)'G', bytes[dataOffset + 3]);

                foundSizes.Add(w);
            }

            Assert.Equal(RequiredIcoSizes, foundSizes.OrderBy(x => x).ToArray());
        }
    }
}
