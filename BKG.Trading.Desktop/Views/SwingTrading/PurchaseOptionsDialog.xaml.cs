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

    public PurchaseOptionsDialog(IReadOnlyCollection<AllocationResult> allocations, decimal availableFunds)
    {
        ArgumentNullException.ThrowIfNull(allocations);
        ArgumentOutOfRangeException.ThrowIfNegative(availableFunds);
        InitializeComponent();
        _model = new PurchaseOptionsDialogModel(allocations, availableFunds);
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

    private void ReviewSelected_Click(object sender, RoutedEventArgs e) =>
        CompleteSelection(_model.Rows.Where(x => x.IsSelected).Select(x => x.Allocation).ToArray());

    private void CompleteSelection(IReadOnlyCollection<AllocationResult> selected)
    {
        if (selected.Count == 0) return;
        SelectedAllocations = selected;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
    private void HeaderCheckBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;

        bool selectAll = !_model.Rows.All(x => x.IsSelected);

        foreach (var row in _model.Rows)
        {
            row.IsSelected = selectAll;
        }
    }
}

public sealed partial class PurchaseAllocationRow : ObservableObject
{
    public AllocationResult Allocation { get; }
    public string Symbol => Allocation.Candidate.Symbol.Value;
    public decimal Score => Allocation.Candidate.Score;
    public decimal AllocationAmount => Allocation.AllocationAmount;
    public decimal CurrentPrice => Allocation.Candidate.CurrentPrice;
    public int Quantity => Allocation.Quantity;
    public decimal ActualInvestment => Allocation.ActualInvestment;
    public decimal UnusedAmount => Allocation.UnusedAmount;

    [ObservableProperty] private bool isSelected;

    public PurchaseAllocationRow(AllocationResult allocation) =>
        Allocation = allocation ?? throw new ArgumentNullException(nameof(allocation));
}

public sealed class PurchaseOptionsDialogModel : ObservableObject
{
    public ObservableCollection<PurchaseAllocationRow> Rows { get; }
    public int AllocationCount => Rows.Count;
    public decimal TotalAllocation => Rows.Sum(x => x.AllocationAmount);
    public decimal AvailableFunds { get; }
    public decimal ProjectedCashBalance => AvailableFunds - Rows.Where(x => x.IsSelected).Sum(x => x.ActualInvestment);
    public decimal TotalInvestment => Rows.Sum(x => x.ActualInvestment);
    public decimal TotalUnused => Rows.Sum(x => x.UnusedAmount);
    public bool HasAllocations => Rows.Count > 0;
    public bool HasNoAllocations => !HasAllocations;
    public int SelectedCount => Rows.Count(x => x.IsSelected);
    public decimal SelectedAllocation => Rows.Where(x => x.IsSelected).Sum(x => x.AllocationAmount);
    private bool _updatingSelection;

    public bool? AllSelected
    {
        get
        {
            if (Rows.Count == 0)
                return false;

            if (Rows.All(x => x.IsSelected))
                return true;

            if (Rows.All(x => !x.IsSelected))
                return false;

            return null;
        }
    }

    public bool HasSelection => SelectedCount > 0;
    public string SelectionSummary => $"Selected: {SelectedCount} of {AllocationCount}  •  ₹{SelectedAllocation:N2}";
    public decimal SelectedPurchaseValue => Rows.Where(x => x.IsSelected).Sum(x => x.ActualInvestment);
    public decimal RemainingAvailableFunds =>AvailableFunds - SelectedPurchaseValue;

    public PurchaseOptionsDialogModel(IEnumerable<AllocationResult> allocations, decimal availableFunds)
    {
        ArgumentNullException.ThrowIfNull(allocations);
        AvailableFunds = availableFunds;
        Rows = new ObservableCollection<PurchaseAllocationRow>(
            allocations.Where(x => x is not null && x.Quantity > 0)
                       .Select(x => new PurchaseAllocationRow(x)));
        foreach (var row in Rows) row.PropertyChanged += Row_PropertyChanged;
    }

    private void Row_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PurchaseAllocationRow.IsSelected)) return;
        NotifySelectionChanged();
    }
    private void NotifySelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedCount));

        OnPropertyChanged(nameof(SelectedAllocation));

        OnPropertyChanged(nameof(HasSelection));

        OnPropertyChanged(nameof(SelectionSummary));

        OnPropertyChanged(nameof(AllSelected));

        OnPropertyChanged(nameof(SelectedPurchaseValue));

        OnPropertyChanged(nameof(RemainingAvailableFunds));
    }
}
