using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DbCompare.Application.Filtering;
using DbCompare.Application.Presentation;
using DbCompare.Domain.Comparison;

namespace DbCompare.Wpf.ViewModels;

/// <summary>A node of the object tree. Holds view state only; the comparison result is never changed here.</summary>
public abstract class TreeNodeViewModel : ObservableObject
{
    private bool _isExpanded;
    private bool _isSelected;

    public abstract string DisplayName { get; }

    /// <summary>Secondary text, such as "3 of 12" on a category or "Modified" on an object.</summary>
    public virtual string? Detail => null;

    public virtual DifferenceStatus? Status => null;

    public virtual ObjectDifference? Difference => null;

    /// <summary>Whether a checkbox is shown. Only objects that can be synchronized as a whole get one.</summary>
    public virtual bool IsCheckable => false;

    public virtual bool? IsChecked { get => null; set { } }

    public ObservableCollection<TreeNodeViewModel> Children { get; } = [];

    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}

/// <summary>"Tables", "Views", ...: groups the top-level objects of one type. Its checkbox is three-state.</summary>
public sealed class CategoryNodeViewModel : TreeNodeViewModel
{
    private readonly string _name;
    private int _total;
    private bool _updating;

    public CategoryNodeViewModel(SchemaObjectType type, string name)
    {
        ObjectType = type;
        _name = name;
    }

    public SchemaObjectType ObjectType { get; }

    public override string DisplayName => _name;

    public override string? Detail => Children.Count == _total ? $"{_total}" : $"{Children.Count} of {_total}";

    public override bool IsCheckable => Children.OfType<ObjectNodeViewModel>().Any(c => c.IsCheckable);

    public override bool? IsChecked
    {
        get
        {
            var checkable = Children.OfType<ObjectNodeViewModel>().Where(c => c.IsCheckable).ToList();
            if (checkable.Count == 0) return false;
            if (checkable.All(c => c.IsChecked == true)) return true;
            if (checkable.All(c => c.IsChecked != true)) return false;
            return null;
        }
        set
        {
            // Clicking an indeterminate box selects everything visible, like most tree pickers.
            var check = value != false;
            _updating = true;
            foreach (var child in Children.OfType<ObjectNodeViewModel>().Where(c => c.IsCheckable))
                child.IsChecked = check;
            _updating = false;
            OnPropertyChanged();
        }
    }

    public void SetObjects(IReadOnlyList<ObjectNodeViewModel> visible, int total)
    {
        _total = total;
        Children.Clear();
        foreach (var node in visible)
            Children.Add(node);
        OnPropertyChanged(nameof(Detail));
        OnPropertyChanged(nameof(IsChecked));
        OnPropertyChanged(nameof(IsCheckable));
    }

    internal void ChildCheckChanged()
    {
        if (!_updating)
            OnPropertyChanged(nameof(IsChecked));
    }
}

/// <summary>A table, view, procedure, function or database trigger. Lives for one comparison, so its checkbox survives filtering.</summary>
public sealed class ObjectNodeViewModel : TreeNodeViewModel
{
    private readonly ObjectDifference _difference;
    private bool _isChecked;

    public ObjectNodeViewModel(ObjectDifference difference)
    {
        _difference = difference;
        // Safe default: pre-select creates and changes, but never pre-select dropping an object that exists only in Target.
        _isChecked = difference.Status is DifferenceStatus.Modified or DifferenceStatus.SourceOnly;
    }

    public CategoryNodeViewModel? Category { get; set; }

    public override ObjectDifference Difference => _difference;

    public override string DisplayName => _difference.QualifiedName;

    public override DifferenceStatus? Status => _difference.Status;

    public override bool IsCheckable => _difference.Status is DifferenceStatus.Modified or DifferenceStatus.SourceOnly or DifferenceStatus.TargetOnly;

    public override bool? IsChecked
    {
        get => IsCheckable && _isChecked;
        set
        {
            if (!IsCheckable || !SetProperty(ref _isChecked, value == true))
                return;
            Category?.ChildCheckChanged();
            CheckChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? CheckChanged;

    /// <summary>Rebuilds the child groups (Columns, Indexes, ...) for the current status filter.</summary>
    public void ApplyChildFilter(DifferenceFilter filter)
    {
        Children.Clear();
        foreach (var group in _difference.Children.GroupBy(c => c.ObjectType).OrderBy(g => GroupOrder(g.Key)))
        {
            var visible = group.Where(filter.MatchesChild).ToList();
            if (visible.Count == 0)
                continue;
            Children.Add(new GroupNodeViewModel(ObjectDefinitionFormatter.SectionHeading(group.Key), visible, group.Count(), filter));
        }
    }

    private static int GroupOrder(SchemaObjectType type) => type switch
    {
        SchemaObjectType.Column => 0,
        SchemaObjectType.Parameter => 1,
        SchemaObjectType.PrimaryKey => 2,
        SchemaObjectType.UniqueConstraint => 3,
        SchemaObjectType.ForeignKey => 4,
        SchemaObjectType.CheckConstraint => 5,
        SchemaObjectType.DefaultConstraint => 6,
        SchemaObjectType.Index => 7,
        SchemaObjectType.Trigger => 8,
        _ => 9,
    };
}

/// <summary>"Columns", "Indexes", ... under a table.</summary>
public sealed class GroupNodeViewModel : TreeNodeViewModel
{
    private readonly string _name;
    private readonly int _visible;
    private readonly int _total;

    public GroupNodeViewModel(string name, IReadOnlyList<ObjectDifference> visible, int total, DifferenceFilter filter)
    {
        _name = name;
        _visible = visible.Count;
        _total = total;
        foreach (var child in visible)
            Children.Add(new ChildNodeViewModel(child, filter));
        IsExpanded = true;
    }

    public override string DisplayName => _name;

    public override string? Detail => _visible == _total ? $"{_total}" : $"{_visible} of {_total}";
}

/// <summary>A column, key, constraint, index, parameter or table trigger.</summary>
public sealed class ChildNodeViewModel : TreeNodeViewModel
{
    private readonly ObjectDifference _difference;

    public ChildNodeViewModel(ObjectDifference difference, DifferenceFilter filter)
    {
        _difference = difference;
        foreach (var grandChild in difference.Children.Where(filter.MatchesChild))
            Children.Add(new ChildNodeViewModel(grandChild, filter));
    }

    public override ObjectDifference Difference => _difference;

    public override string DisplayName => _difference.Name;

    public override DifferenceStatus? Status => _difference.Status;
}
