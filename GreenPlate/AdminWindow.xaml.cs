using System.Net.Http.Json;
using GreenPlate.Classes;
namespace GreenPlate;

public partial class AdminWindow : ContentPage
{
	private static readonly HttpClient client = new HttpClient
	{
		BaseAddress = new Uri("http://localhost:8000"),
		Timeout = TimeSpan.FromSeconds(15)
	};

	public AdminWindow()
	{
		InitializeComponent();
		ListViewPeople.ItemTapped += ItemSelectedChange;
		BackendButton.Clicked += FetchData;
	}

    private async void FetchData(object? sender, EventArgs e)
    {
        try
		{
            var response = await ApiClient.Http.GetAsync("admin/requests");

            if (!response.IsSuccessStatusCode)
            {
                ErgebnisLabel.Text =
                    $"Fehler {(int)response.StatusCode}: {await ApiClient.ReadErrorAsync(response)}";
                return;
            }

            var requests = await response.Content.ReadFromJsonAsync<List<CompanyRequest>>();

            ListViewPeople.ItemsSource = requests;
        }

		catch (Exception ex)
		{
			ErgebnisLabel.Text = "Fehler: " + ex.Message;
		}
    }

    private void ItemSelectedChange(object sender, ItemTappedEventArgs e)
    {
        if (ListViewPeople.SelectedItem != null)
		{
			ErgebnisLabel.Text = ListViewPeople.SelectedItem.ToString();
		}
		else
		{
			ErgebnisLabel.Text = "Nothing selected";
		}

		ErgebnisLabel.Text = "Nothing selected";
    }
	
}