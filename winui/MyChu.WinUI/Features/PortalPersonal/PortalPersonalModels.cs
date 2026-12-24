using System.Text.Json;

namespace MyChu_WinUI.Features.PortalPersonal;

public enum PortalInfoKind
{
    CampusCard,
    Email,
    Library,
    TaskCenter,
}

/// <summary>个人数据页面的一项（对照 Flutter PortalPersonalInfo）。</summary>
public sealed record PortalPersonalInfo(
    PortalInfoKind Kind,
    string Title,
    string MainInfo,
    string SubInfo)
{
    public string HomeValue
    {
        get
        {
            var primary = Kind switch
            {
                PortalInfoKind.CampusCard => SubInfo,
                PortalInfoKind.Email => MainInfo,
                PortalInfoKind.Library => SubInfo,
                _ => MainInfo,
            };
            return NumberIn(primary) ?? NumberIn(MainInfo) ?? NumberIn(SubInfo) ?? "—";
        }
    }

    public string HomeLabel => Kind switch
    {
        PortalInfoKind.CampusCard => "余额",
        PortalInfoKind.Email => "封未读",
        PortalInfoKind.Library => "本未还",
        _ => "待办",
    };

    private static string? NumberIn(string value)
    {
        var match = System.Text.RegularExpressions.Regex.Match(value, "-?\\d+(?:\\.\\d+)?");
        return match.Success ? match.Value : null;
    }
}

public sealed record PortalPersonalDataSeed(
    string Id,
    string Title,
    JsonElement ExtraInfo,
    string MainInfo,
    string SubInfo,
    bool NeedRetrieve);

public sealed class PortalAuthenticationException : Exception
{
    public PortalAuthenticationException(string message = "门户登录状态已失效，请重新登录后重试。")
        : base(message)
    {
    }
}

public sealed class PortalApiException : Exception
{
    public PortalApiException(string message) : base(message)
    {
    }
}
