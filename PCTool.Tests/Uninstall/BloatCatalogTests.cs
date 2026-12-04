using PCTool.Core.Uninstall;

namespace PCTool.Tests.Uninstall;

public class BloatCatalogTests
{
    private static StoreApp App(string name, bool framework = false, string sig = "Store")
        => new(name, name + "_1.0.0.0_x64__8wekyb3d8bbwe", "1.0.0.0", "CN=X", framework, false, sig, false);

    [Theory]
    [InlineData("Microsoft.BingNews", true)]
    [InlineData("king.com.CandyCrushSaga", true)]
    [InlineData("A278AB0D.MarchofEmpires", true)]          // khớp kiểu *Id* như Win11Debloat
    [InlineData("microsoft.windowsfeedbackhub", true)]     // không phân biệt hoa thường
    [InlineData("Microsoft.WindowsCalculator", false)]
    [InlineData("Microsoft.WindowsAlarms", false)]         // cố ý bỏ: nhiều người dùng báo thức
    [InlineData("Microsoft.MicrosoftStickyNotes", false)]
    [InlineData("MicrosoftCorporationII.QuickAssist", false)]
    [InlineData("Microsoft.WindowsStore", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsBloat(string? name, bool expected) => Assert.Equal(expected, BloatCatalog.IsBloat(name));

    [Fact]
    public void Suggest_NeverOverridesSafetyPolicy()
    {
        Assert.True(BloatCatalog.Suggest(App("Microsoft.BingWeather")));
        Assert.False(BloatCatalog.Suggest(App("Microsoft.BingWeather", framework: true)));
        Assert.False(BloatCatalog.Suggest(App("Microsoft.BingWeather", sig: "System")));
        Assert.False(BloatCatalog.Suggest(App("Microsoft.Windows.DevHome")));   // tên lõi Windows: chính sách chặn
        Assert.False(BloatCatalog.Suggest(App("Microsoft.Paint")));
    }

    [Fact]
    public void Ids_UniqueAndNoCoreWindowsApps()
    {
        Assert.Equal(BloatCatalog.Ids.Count, BloatCatalog.Ids.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (var core in new[] { "Microsoft.WindowsStore", "Microsoft.DesktopAppInstaller", "Microsoft.SecHealthUI", "Microsoft.WindowsTerminal", "Microsoft.Windows.Photos" })
            Assert.False(BloatCatalog.IsBloat(core), core);
    }
}
