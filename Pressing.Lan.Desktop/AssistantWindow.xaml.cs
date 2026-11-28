using System.Windows;
using Pressing.Lan.Desktop.Services;

namespace Pressing.Lan.Desktop;

public partial class AssistantWindow : Window
{
    private readonly PressingApiClient _api;
    public AssistantWindow(PressingApiClient api){InitializeComponent();_api=api;Loaded+=async(_,_)=>await LoadAsync();}
    private async Task LoadAsync()
    {
        try{InsightsList.ItemsSource=await _api.LoadAssistantInsightsAsync();StatusText.Text="Analyse actualisée à "+DateTime.Now.ToString("HH:mm")+".";}
        catch(Exception ex){StatusText.Text=ex.Message;}
    }
    private async void Refresh_Click(object sender,RoutedEventArgs e)=>await LoadAsync();
}
