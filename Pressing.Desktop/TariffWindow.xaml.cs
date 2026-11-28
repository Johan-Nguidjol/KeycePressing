using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using Pressing.Desktop.Services;

namespace Pressing.Desktop;

public partial class TariffWindow : Window
{
    private readonly PressingDataService _data;
    private readonly ObservableCollection<TariffEditRow> _rows;

    public TariffWindow(PressingDataService data, IReadOnlyList<PressingDataService.TariffRow> tariffs)
    {
        InitializeComponent();
        _data = data;
        _rows = new ObservableCollection<TariffEditRow>(tariffs.Select(x => new TariffEditRow(x.Id, x.Name, x.Price, x.DisplayOrder, x.IsActive)));
        TariffsGrid.ItemsSource = _rows;
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        _rows.Add(new TariffEditRow(null, string.Empty, 0m, _rows.Count, true));
        TariffsGrid.SelectedIndex = _rows.Count - 1;
        TariffsGrid.ScrollIntoView(TariffsGrid.SelectedItem);
        TariffsGrid.BeginEdit();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Recharger les tarifs Supabase et remplacer les changements non enregistrés ?", "Actualiser les tarifs", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        try
        {
            MessageText.Text = "Actualisation…";
            var tariffs = await _data.LoadTariffsAsync();
            _rows.Clear();
            foreach (var tariff in tariffs)
                _rows.Add(new TariffEditRow(tariff.Id, tariff.Name, tariff.Price, tariff.DisplayOrder, tariff.IsActive));
            MessageText.Text = $"{_rows.Count} tarif(s) chargé(s).";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Actualisation impossible", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        TariffsGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        TariffsGrid.CommitEdit(DataGridEditingUnit.Row, true);
        var changes = _rows.Where(x => x.Id is not null || !string.IsNullOrWhiteSpace(x.Name)).ToArray();
        if (changes.Any(x => string.IsNullOrWhiteSpace(x.Name) || x.Price < 0))
        {
            MessageBox.Show(this, "Chaque catégorie doit avoir un nom et un prix égal ou supérieur à zéro.", "Tarif invalide", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        try
        {
            foreach (var row in changes)
                await _data.SaveTariffAsync(row.Id, row.Name.Trim(), row.Price, row.IsActive, row.DisplayOrder);
            MessageText.Text = "Tarifs enregistrés.";
            DialogResult = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Enregistrement des tarifs impossible", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    public sealed class TariffEditRow : INotifyPropertyChanged
    {
        private string _name;
        private decimal _price;
        private int _displayOrder;
        private bool _isActive;
        public TariffEditRow(Guid? id, string name, decimal price, int displayOrder, bool isActive)
        { Id = id; _name = name; _price = price; _displayOrder = displayOrder; _isActive = isActive; }
        public Guid? Id { get; }
        public string Name { get => _name; set => Set(ref _name, value); }
        public decimal Price { get => _price; set => Set(ref _price, value); }
        public int DisplayOrder { get => _displayOrder; set => Set(ref _displayOrder, value); }
        public bool IsActive { get => _isActive; set => Set(ref _isActive, value); }
        public event PropertyChangedEventHandler? PropertyChanged;
        private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
        { if (EqualityComparer<T>.Default.Equals(field, value)) return; field = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name)); }
    }
}
