using OpenA50.Model;

namespace OpenA50.Tests;

public class EqLibraryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "opena50-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _path;

    public EqLibraryTests()
    {
        Directory.CreateDirectory(_dir);
        _path = Path.Combine(_dir, "eq-library.json");
        File.WriteAllText(_path, "[]"); // 已有文件：不会去导入 ACC 的预设
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private const string AccFile = "﻿[General]\r\nName=Studio Copy\r\n\r\n[Eq_Bands]\r\n"
        + "Eq_Band_1=0\r\nEq_Band_2=0\r\nEq_Band_3=0\r\nEq_Band_4=5\r\nEq_Band_5=7\r\n"
        + "Eq_Freq_Band_1=95\r\nEq_Freq_Band_2=419\r\nEq_Freq_Band_3=783\r\nEq_Freq_Band_4=3499\r\nEq_Freq_Band_5=6100\r\n"
        + "Eq_Bandwidth_2=1\r\nEq_Bandwidth_3=2\r\nEq_Bandwidth_4=1\r\n";

    [Fact]
    public void ParseAstroEq_ReadsAccFormat()
    {
        var p = EqLibrary.ParseAstroEq(AccFile, "fallback");
        Assert.Equal("Studio Copy", p.Name);
        Assert.Equal([0, 0, 0, 5, 7], p.Gains);
        Assert.Equal([95, 419, 783, 3499, 6100], p.Hz);
        Assert.Equal([0, 4096, 8192, 4096, 0], p.Bw);
        Assert.True(p.Curve.SameAs(EqLibrary.BuiltIns.Single(b => b.Name == "STUDIO").Curve));
    }

    [Fact]
    public void FormatThenParse_RoundTrips()
    {
        var src = EqLibrary.BuiltIns.Single(b => b.Name == "A50 MOD KIT");
        var back = EqLibrary.ParseAstroEq(EqLibrary.FormatAstroEq(src), "x");
        Assert.True(back.Curve.SameAs(src.Curve));
        Assert.Equal(src.Name, back.Name);
    }

    [Fact]
    public void ParseAstroEq_ClampsOutOfRange()
    {
        var p = EqLibrary.ParseAstroEq(AccFile.Replace("Eq_Band_5=7", "Eq_Band_5=12").Replace("Eq_Freq_Band_1=95", "Eq_Freq_Band_1=20"), "x");
        Assert.Equal(7, p.Gains[4]);
        Assert.Equal(80, p.Hz[0]);
    }

    [Fact]
    public void ParseAstroEq_RejectsOtherFiles()
        => Assert.Throws<FormatException>(() => EqLibrary.ParseAstroEq("[x]\na=1", "x"));

    [Fact]
    public void AddRenameDelete_PersistsAndKeepsNamesUnique()
    {
        var lib = new EqLibrary(_path);
        var a = lib.Add("Mine", EqLibrary.Flat);
        var b = lib.Add("Mine", EqLibrary.Flat);
        Assert.Equal("Mine (2)", b.Name);
        Assert.Equal("自定义 1", lib.NextName("自定义"));

        lib.Rename(a.Id, "Renamed");
        var reloaded = new EqLibrary(_path);
        Assert.Contains(reloaded.All(), p => p.Name == "Renamed");
        Assert.Equal(5 + 2, reloaded.All().Count);

        reloaded.Delete(b.Id);
        Assert.Equal(5 + 1, new EqLibrary(_path).All().Count);
    }

    [Fact]
    public void BuiltInsCannotBeChanged()
    {
        var lib = new EqLibrary(_path);
        Assert.Throws<ArgumentException>(() => lib.Delete("builtin-astro"));
        Assert.Throws<ArgumentException>(() => lib.Rename("builtin-astro", "x"));
    }

    [Fact]
    public void Import_SkipsCurvesAlreadyInLibrary()
    {
        var f = Path.Combine(_dir, "a.astroeq");
        File.WriteAllText(f, AccFile); // 和内置 STUDIO 相同
        var lib = new EqLibrary(_path);
        Assert.Equal(0, lib.Import([f]));
        File.WriteAllText(f, AccFile.Replace("Eq_Band_1=0", "Eq_Band_1=3"));
        Assert.Equal(1, lib.Import([f]));
    }
}
