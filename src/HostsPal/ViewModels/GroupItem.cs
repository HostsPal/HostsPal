using HostsPal.Infrastructure;

namespace HostsPal.ViewModels;

public enum GroupKind { All, Ungrouped, Named }

/// <summary>Entry of the group list (filter + group checkbox).</summary>
public sealed class GroupItem : ObservableObject
{
    private int _total;
    private int _active;

    public GroupItem(GroupKind kind, string name)
    {
        Kind = kind;
        Name = name;
    }

    public GroupKind Kind { get; }
    public string Name { get; }
    public bool IsNamed => Kind == GroupKind.Named;

    public string DisplayName => Kind switch
    {
        GroupKind.All => Loc.T("Groups.All"),
        GroupKind.Ungrouped => Loc.T("Groups.Ungrouped"),
        _ => Name
    };

    public string Glyph => Kind switch
    {
        GroupKind.All => "",       // Liste
        GroupKind.Ungrouped => "", // Ordner-offen
        _ => ""                    // Ordner
    };

    public int Total
    {
        get => _total;
        set { if (SetField(ref _total, value)) Notify(); }
    }

    public int Active
    {
        get => _active;
        set { if (SetField(ref _active, value)) Notify(); }
    }

    /// <summary>true = all active, false = none, null = mixed.</summary>
    public bool? State => Total == 0 || Active == 0 ? false : Active == Total ? true : null;

    public string CountText => Total == 0 ? "0" : $"{Active}/{Total}";

    /// <summary>Forces a checkbox refresh after a click.</summary>
    public void Notify()
    {
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(CountText));
    }

    public bool Matches(string group) => Kind switch
    {
        GroupKind.All => true,
        GroupKind.Ungrouped => string.IsNullOrEmpty(group),
        _ => string.Equals(group, Name, StringComparison.OrdinalIgnoreCase)
    };
}

public sealed record Option<T>(T Value, string Name);
