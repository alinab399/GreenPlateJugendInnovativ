namespace GreenPlate;

public partial class AppShell : Shell
{
    public AppShell()
    {
        InitializeComponent();


        Routing.RegisterRoute(nameof(NewPage1), typeof(NewPage1));
        Routing.RegisterRoute(nameof(RegistrateWindow), typeof(RegistrateWindow));
        Routing.RegisterRoute(nameof(MainPage), typeof(MainPage));
    }
}