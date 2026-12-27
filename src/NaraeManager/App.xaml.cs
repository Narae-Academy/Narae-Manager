using System.Windows;
using QuestPDF.Infrastructure;

namespace NaraeManager;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        QuestPDF.Settings.CheckIfAllTextGlyphsAreAvailable = true;
        Database.Initialize();
        base.OnStartup(e);
    }
}
