using BKG.Trading.Domain.Entities;
using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;

namespace BKG.Trading.Desktop.Views.SwingTrading;

public partial class PurchaseOptionsDialog : Window
{
    private readonly PurchaseOptionsDialogModel _model;

    public IReadOnlyCollection<AllocationResult> SelectedAllocations { get; private set; } = [];

    public PurchaseOptionsDialog(IReadOnlyCollection<AllocationResult> allocations)
    {
        ArgumentNullException.ThrowIfNull(allocations);
        InitializeComponent();
        _model = new PurchaseOptionsDialogModel(allocations);
        DataContext = _model;

        if (!_model.HasAllocations)
        {
            Height = 550;
            MinHeight = 500;
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in _model.Rows)
            row.IsSelected = true;
    }

    private void ClearAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in _model.Rows)
            row.IsSelected = false;
    }

    private void ReviewSelected_Click(object sender, RoutedEventArgs e)
    {
        CompleteSelection(_model.Rows.Where(x => x.IsSelected).Select(x => x.Allocation).ToArray());
    }

    private void PurchaseAll_Click(object sender, RoutedEventArgs e)
    {
        CompleteSelection(_model.Rows.Select(x => x.Allocation).ToArray());
    }

    private void CompleteSelection(IReadOnlyCollection<AllocationResult> selected)
    {
        if (selected.Count == 0) return;
        SelectedAllocations = selected;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}

public sealed partial class PurchaseAllocationRow : ObservableObject
{
    public AllocationResult Allocation { get; }
    public string Symbol => Allocation.Symbol.Value;
    public decimal AllocationAmount => Allocation.AllocationAmount;
    public decimal CurrentPrice => Allocation.CurrentPrice;
    public int Quantity => Allocation.Quantity;
    public decimal ActualInvestment => Allocation.ActualInvestment;
    public decimal UnusedAmount => Allocation.UnusedAmount;

    [ObservableProperty]
    private bool isSelected;

    public PurchaseAllocationRow(AllocationResult allocation)
    {
        Allocation = allocation ?? throw new ArgumentNullException(nameof(allocation));
    }
}

public sealed class PurchaseOptionsDialogModel : ObservableObject
{
    public ObservableCollection<PurchaseAllocationRow> Rows { get; }

    public int AllocationCount => Rows.Count;
    public decimal TotalAllocation => Rows.Sum(x => x.AllocationAmount);
    public decimal TotalInvestment => Rows.Sum(x => x.ActualInvestment);
    public decimal TotalUnused => Rows.Sum(x => x.UnusedAmount);
    public bool HasAllocations => Rows.Count > 0;
    public bool HasNoAllocations => !HasAllocations;
    public int SelectedCount => Rows.Count(x => x.IsSelected);
    public decimal SelectedInvestment => Rows.Where(x => x.IsSelected).Sum(x => x.ActualInvestment);
    public bool HasSelection => SelectedCount > 0;
    public string SelectionSummary => $"Selected: {SelectedCount} of {AllocationCount}  •  ₹{SelectedInvestment:N2}";

    public PurchaseOptionsDialogModel(IEnumerable<AllocationResult> allocations)
    {
        ArgumentNullException.ThrowIfNull(allocations);
        Rows = new ObservableCollection<PurchaseAllocationRow>(
            allocations.Where(x => x is not null && x.Quantity > 0)
                       .Select(x => new PurchaseAllocationRow(x)));
        foreach (var row in Rows)
            row.PropertyChanged += Row_PropertyChanged;
    }

    private void Row_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PurchaseAllocationRow.IsSelected)) return;
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(SelectedInvestment));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(SelectionSummary));
    }
}
