using System.Windows;
namespace Pressing.Lan.Desktop;
/// <summary>
/// Fenêtre À propos affichant les informations de version et de licence.
/// </summary>
public partial class AboutWindow:Window{public AboutWindow(){InitializeComponent();}private void Close_Click(object sender,RoutedEventArgs e)=>Close();}
