using System.Text.Json.Serialization;
using HostsPal.Infrastructure;

namespace HostsPal.Models;

/// <summary>A remote blocklist (hosts, domain or adblock format).</summary>
public sealed class RemoteSource : ObservableObject
{
    private bool _enabled = true;
    private string _name = "";
    private string _url = "";
    private int _entryCount;
    private DateTime? _lastUpdate;
    private DateTime? _lastChecked;
    private int? _httpStatus;
    private string? _lastError;
    private bool _isUpdating;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (!SetField(ref _enabled, value)) return;
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(ShowsError));
        }
    }
    public string Name { get => _name; set => SetField(ref _name, (value ?? "").Trim()); }
    public string Url { get => _url; set => SetField(ref _url, (value ?? "").Trim()); }

    /// <summary>Number of unique host names in the last download.</summary>
    public int EntryCount { get => _entryCount; set => SetField(ref _entryCount, value); }

    /// <summary>Last download with new content.</summary>
    public DateTime? LastUpdate { get => _lastUpdate; set => SetField(ref _lastUpdate, value); }

    /// <summary>Last check, including 304 and errors.</summary>
    public DateTime? LastChecked { get => _lastChecked; set => SetField(ref _lastChecked, value); }

    public int? HttpStatus
    {
        get => _httpStatus;
        set { if (SetField(ref _httpStatus, value)) OnPropertyChanged(nameof(StatusText)); }
    }

    public string? LastError
    {
        get => _lastError;
        set
        {
            if (SetField(ref _lastError, value))
            {
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(HasError));
                OnPropertyChanged(nameof(ShowsError));
            }
        }
    }

    public string? ETag { get; set; }
    public string? LastModified { get; set; }

    private bool _isWildcardList;

    /// <summary>Mostly wildcard entries, whose subdomains a hosts file cannot block.</summary>
    public bool IsWildcardList
    {
        get => _isWildcardList;
        set { if (SetField(ref _isWildcardList, value)) OnPropertyChanged(nameof(StatusText)); }
    }

    [JsonIgnore]
    public bool IsUpdating
    {
        get => _isUpdating;
        set { if (SetField(ref _isUpdating, value)) OnPropertyChanged(nameof(StatusText)); }
    }

    [JsonIgnore] public bool HasError => !string.IsNullOrEmpty(LastError);

    /// <summary>Errors of a switched-off list do not matter.</summary>
    [JsonIgnore] public bool ShowsError => Enabled && HasError;

    [JsonIgnore]
    public string StatusText =>
        IsUpdating ? Loc.T("Source.Loading")
        : !Enabled ? (EntryCount > 0 && LastUpdate is DateTime d ? Loc.T("Source.InactiveLoaded", d) : Loc.T("Source.Inactive"))
        : HasError ? (HttpStatus is int c ? $"HTTP {c} – {LastError}" : Loc.T("Source.Error", LastError))
        : (HttpStatus switch
        {
            null => Loc.T("Source.NotLoaded"),
            200 => Loc.T("Source.Ok"),
            304 => Loc.T("Source.NotModified"),
            int code => $"HTTP {code}"
        }) + (IsWildcardList ? " – " + Loc.T("Source.WildcardNotice") : "");
}
