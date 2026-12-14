namespace GreenPlate;

public partial class AppShell : Shell
{
    public AppShell()
    {
        InitializeComponent();


        Routing.RegisterRoute(nameof(NewPage1), typeof(NewPage1));
<<<<<<< HEAD
        Routing.RegisterRoute(nameof(RegistrateWindow), typeof(RegistrateWindow));
        Routing.RegisterRoute(nameof(MainPage), typeof(MainPage));
=======
        Routing.RegisterRoute(nameof(RegisterPage), typeof(RegisterPage));
>>>>>>> 508fff25981e2893009456534599558d836a0049
    }
}