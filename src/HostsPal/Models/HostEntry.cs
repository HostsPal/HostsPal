using System.Text.Json.Serialization;
using HostsPal.Infrastructure;
using HostsPal.Services;

namespace HostsPal.Models;

/// <summary>An own hosts entry (one address, one name).</summary>
public sealed class HostEntry : ObservableObject
{
    private bool _enabled = true;
    private string _ip = "127.0.0.1";
    private string _host = "";
    private string _comment = "";
    private string _group = "";

    public bool Enabled
    {
        get => _enabled;
        set => SetField(ref _enabled, value);
    }

    public string Ip
    {
        get => _ip;
        set { if (SetField(ref _ip, (value ?? "").Trim())) OnPropertyChanged(nameof(IsValid)); }
    }

    public string Host
    {
        get => _host;
        set { if (SetField(ref _host, (value ?? "").Trim())) OnPropertyChanged(nameof(IsValid)); }
    }

    public string Comment
    {
        get => _comment;
        set => SetField(ref _comment, (value ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim());
    }

    public string Group
    {
        get => _group;
        set => SetField(ref _group, (value ?? "").Trim());
    }

    [JsonIgnore]
    public bool IsValid => HostsParser.IsValidIp(Ip) && HostsParser.IsValidHostname(Host);

    /// <summary>The entry as a hosts line; commented out if disabled.</summary>
    public string ToHostsLine()
    {
        var line = $"{Ip}\t{Host}";
        if (!string.IsNullOrEmpty(Comment)) line += $"\t# {Comment}";
        return Enabled ? line : "# " + line;
    }

    public HostEntry Clone() => new()
    {
        Enabled = Enabled, Ip = Ip, Host = Host, Comment = Comment, Group = Group
    };

    public void CopyFrom(HostEntry other)
    {
        Enabled = other.Enabled;
        Ip = other.Ip;
        Host = other.Host;
        Comment = other.Comment;
        Group = other.Group;
    }
}
