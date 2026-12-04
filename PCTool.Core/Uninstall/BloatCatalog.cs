using System.Text.RegularExpressions;

namespace PCTool.Core.Uninstall;

/// <summary>
/// Gợi ý app rác/quảng cáo cài sẵn trong Windows để tick nhanh ở trang Gỡ ứng dụng.
/// Danh sách lấy từ các app Win11Debloat chọn sẵn và đánh giá "safe" (Raphire/Win11Debloat, MIT, xem THIRD-PARTY-NOTICES.md),
/// bỏ bớt app nhiều người vẫn dùng (Đồng hồ/báo thức, Sticky Notes, Ghi âm, Quick Assist, OneNote).
/// Chỉ là GỢI Ý: vẫn qua StoreAppPolicy + FixExecutor (chạy thử, điểm khôi phục) như gỡ tay.
/// </summary>
public static class BloatCatalog
{
    public static IReadOnlyList<string> Ids { get; } = new[]
    {
        "Clipchamp.Clipchamp", "Microsoft.3DBuilder", "Microsoft.549981C3F5F10", "Microsoft.BingFinance",
        "Microsoft.BingFoodAndDrink", "Microsoft.BingHealthAndFitness", "Microsoft.BingNews", "Microsoft.BingSports",
        "Microsoft.BingTranslator", "Microsoft.BingTravel", "Microsoft.BingWeather", "Microsoft.Windows.AIHub",
        "Microsoft.PCManager", "Microsoft.MicrosoftPCManager", "Microsoft.Getstarted", "Microsoft.Messaging",
        "Microsoft.Microsoft3DViewer", "Microsoft.MicrosoftJournal", "Microsoft.MicrosoftOfficeHub", "Microsoft.MicrosoftPowerBIForWindows",
        "Microsoft.MicrosoftSolitaireCollection", "Microsoft.MixedReality.Portal", "Microsoft.NetworkSpeedTest", "Microsoft.Office.Sway",
        "Microsoft.OneConnect", "Microsoft.Print3D", "Microsoft.PowerAutomateDesktop", "Microsoft.SkypeApp",
        "Microsoft.Todos", "Microsoft.Windows.DevHome", "Microsoft.WindowsFeedbackHub", "Microsoft.WindowsMaps",
        "Microsoft.XboxApp", "Microsoft.ZuneVideo", "MicrosoftCorporationII.MicrosoftFamily", "MicrosoftTeams",
        "MSTeams", "ACGMediaPlayer", "ActiproSoftwareLLC", "AdobeSystemsIncorporated.AdobePhotoshopExpress",
        "Amazon.com.Amazon", "AmazonVideo.PrimeVideo", "Asphalt8Airborne", "AutodeskSketchBook",
        "CaesarsSlotsFreeCasino", "COOKINGFEVER", "CyberLinkMediaSuiteEssentials", "DisneyMagicKingdoms",
        "Disney.37853FC22B2CE", "DrawboardPDF", "Duolingo-LearnLanguagesforFree", "FACEBOOK.FACEBOOK",
        "FarmVille2CountryEscape", "Flipboard", "HiddenCity", "HULULLC.HULUPLUS",
        "iHeartRadio", "Facebook.Instagram", "king.com.BubbleWitch3Saga", "king.com.CandyCrushSaga",
        "king.com.CandyCrushSodaSaga", "LinkedInforWindows", "MarchofEmpires", "4DF9E0F8.Netflix",
        "NYTCrossword", "OneCalendar", "PandoraMediaInc", "PhototasticCollage",
        "PicsArt-PhotoStudio", "PolarrPhotoEditorAcademicEdition", "flaregamesGmbH.RoyalRevolt", "Sidia.LiveWallpaper",
        "SlingTV", "SpotifyAB.SpotifyMusic", "BytedancePte.Ltd.TikTok", "TuneInRadio",
        "WinZipUniversal",
    };

    // Khớp như Win11Debloat (*Id*): tên gói chứa Id, ví dụ "A278AB0D.MarchofEmpires" khớp "MarchofEmpires".
    private static readonly Regex Match = new(
        "(" + string.Join("|", Ids.Select(Regex.Escape)) + ")",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool IsBloat(string? packageName) => !string.IsNullOrWhiteSpace(packageName) && Match.IsMatch(packageName);

    /// <summary>App rác VÀ được phép gỡ (không phải lõi Windows, không phải thư viện).</summary>
    public static bool Suggest(StoreApp app) => IsBloat(app.Name) && StoreAppPolicy.Evaluate(app).Allowed;
}
