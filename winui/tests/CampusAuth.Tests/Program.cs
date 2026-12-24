using MyChu_WinUI.Services;

// All inputs are synthetic URL strings. Only CampusAuthRules pure functions run:
// no network client, browser, account storage, DPAPI or CampusAuthState is linked.
var cases = new (string Name, string? Url, bool Trusted, bool Login, bool Service)[]
{
    ("null", null, false, false, false),
    ("empty", "", false, false, false),
    ("whitespace", "   ", false, false, false),
    ("malformed", "not a URL", false, false, false),
    ("relative login", "/authserver/login", false, false, false),
    ("scheme relative", "//ids.chd.edu.cn/authserver/login", false, false, false),
    ("invalid port", "https://ids.chd.edu.cn:65536/authserver/login", false, false, false),

    ("IDS HTTPS origin", "https://ids.chd.edu.cn/", true, false, false),
    ("identity HTTPS origin", "https://identity.chd.edu.cn/", true, false, false),
    ("IDS default port", "https://ids.chd.edu.cn:443/authserver/login", true, true, false),
    ("identity default port", "https://identity.chd.edu.cn:443/authserver/login", true, true, false),
    ("mixed case origin", "HTTPS://IDS.CHD.EDU.CN/authserver/login", true, true, false),
    ("mixed case identity", "https://IDENTITY.ChD.EdU.Cn/authserver/login", true, true, false),
    ("trusted callback", "https://ids.chd.edu.cn/authserver/mobile/callback", true, false, false),
    ("trusted identity callback", "https://identity.chd.edu.cn/auth/realms/chd/broker/callback", true, false, false),

    ("CAS authserver login", "https://ids.chd.edu.cn/authserver/login", true, true, false),
    ("CAS service query", "https://ids.chd.edu.cn/authserver/login?service=https%3A%2F%2Fportal.chd.edu.cn", true, true, false),
    ("CAS mixed case path", "https://ids.chd.edu.cn/AUTHSERVER/LOGIN", true, true, false),
    ("CAS realm login", "https://identity.chd.edu.cn/auth/realms/chd/protocol/cas/login", true, true, false),
    ("CAS path on IDS", "https://ids.chd.edu.cn/realms/chd/protocol/cas/login", true, true, false),
    ("CAS mixed case realm path", "https://identity.chd.edu.cn/auth/realms/chd/PROTOCOL/CAS/LOGIN", true, true, false),
    ("OIDC authorization", "https://identity.chd.edu.cn/auth/realms/chd/protocol/openid-connect/auth", true, true, false),
    ("OIDC authorization query", "https://identity.chd.edu.cn/realms/chd/protocol/openid-connect/auth?client_id=fixture&response_type=code", true, true, false),
    ("OIDC path on IDS", "https://ids.chd.edu.cn/realms/chd/protocol/openid-connect/auth", true, true, false),
    ("OIDC mixed case path", "https://identity.chd.edu.cn/realms/chd/PROTOCOL/OPENID-CONNECT/AUTH", true, true, false),
    ("login action", "https://identity.chd.edu.cn/auth/realms/chd/login-actions/authenticate", true, true, false),
    ("login action mixed case", "https://identity.chd.edu.cn/realms/chd/LOGIN-ACTIONS/required-action", true, true, false),
    ("login query is not a path", "https://ids.chd.edu.cn/?next=/authserver/login", true, false, false),
    ("login fragment is not a path", "https://identity.chd.edu.cn/#/protocol/openid-connect/auth", true, false, false),
    ("generic login is not recognized", "https://ids.chd.edu.cn/login", true, false, false),
    ("CAS logout is not login", "https://identity.chd.edu.cn/realms/chd/protocol/cas/logout", true, false, false),
    ("OIDC token is not login", "https://identity.chd.edu.cn/realms/chd/protocol/openid-connect/token", true, false, false),
    ("nested authserver is not prefix", "https://ids.chd.edu.cn/other/authserver/login", true, false, false),

    ("reject HTTP IDS", "http://ids.chd.edu.cn/authserver/login", false, false, false),
    ("reject HTTP identity", "http://identity.chd.edu.cn/authserver/login", false, false, false),
    ("reject HTTP with port 443", "http://ids.chd.edu.cn:443/authserver/login", false, false, false),
    ("reject HTTPS port 80", "https://ids.chd.edu.cn:80/authserver/login", false, false, false),
    ("reject IDS alternate port", "https://ids.chd.edu.cn:8443/authserver/login", false, false, false),
    ("reject identity alternate port", "https://identity.chd.edu.cn:444/authserver/login", false, false, false),
    ("reject zero port", "https://ids.chd.edu.cn:0/authserver/login", false, false, false),
    ("reject userinfo", "https://fixture@ids.chd.edu.cn/authserver/login", false, false, false),
    ("reject identity userinfo", "https://fixture@identity.chd.edu.cn/realms/chd/protocol/openid-connect/auth", false, false, false),
    ("reject identity as userinfo", "https://ids.chd.edu.cn@evil.test/authserver/login", false, false, false),
    ("reject evil IDS suffix", "https://ids.chd.edu.cn.evil.test/authserver/login", false, false, false),
    ("reject evil identity suffix", "https://identity.chd.edu.cn.evil.test/realms/chd/protocol/openid-connect/auth", false, false, false),
    ("reject similar host", "https://evilids.chd.edu.cn/authserver/login", false, false, true),
    ("identity child is only service", "https://child.identity.chd.edu.cn/authserver/login", false, false, true),
    ("IDS child is only service", "https://child.ids.chd.edu.cn/authserver/login", false, false, true),
    ("reject trailing dot exact host", "https://ids.chd.edu.cn./authserver/login", false, false, false),
    ("reject external query bait", "https://evil.test/?next=https://ids.chd.edu.cn/authserver/login", false, false, false),
    ("reject external IP", "https://127.0.0.1/authserver/login", false, false, false),

    ("campus apex HTTPS", "https://chd.edu.cn/", false, false, true),
    ("campus apex HTTP", "http://chd.edu.cn/", false, false, true),
    ("campus case insensitive", "https://PORTAL.ChD.EdU.Cn/", false, false, true),
    ("campus nested host", "https://one.two.chd.edu.cn/", false, false, true),
    ("campus portal login is not identity", "https://portal.chd.edu.cn/authserver/login", false, false, true),
    ("campus OIDC path is not identity", "https://portal.chd.edu.cn/realms/chd/protocol/openid-connect/auth", false, false, true),
    ("campus HTTP service", "http://bkjw.chd.edu.cn/eams/home.action", false, false, true),
    ("campus course service", "https://course-online.chd.edu.cn/user/index", false, false, true),
    // Service classification intentionally has no identity-style port restriction.
    ("campus alternate HTTPS port", "https://portal.chd.edu.cn:8443/", false, false, true),
    ("campus alternate HTTP port", "http://portal.chd.edu.cn:8080/", false, false, true),
    ("reject campus userinfo", "https://fixture@portal.chd.edu.cn/", false, false, false),
    ("reject campus apex userinfo", "http://fixture@chd.edu.cn/", false, false, false),
    ("reject evil campus suffix", "https://chd.edu.cn.evil.test/", false, false, false),
    ("reject evil service suffix", "https://portal.chd.edu.cn.evil.test/", false, false, false),
    ("reject missing label boundary", "https://evilchd.edu.cn/", false, false, false),
    ("reject foreign host", "https://chd.edu.com/", false, false, false),
    ("reject FTP identity", "ftp://ids.chd.edu.cn/authserver/login", false, false, false),
    ("reject FTP campus", "ftp://portal.chd.edu.cn/", false, false, false),
    ("reject websocket campus", "wss://portal.chd.edu.cn/", false, false, false),
    ("reject file", "file:///portal.chd.edu.cn/", false, false, false),
    ("reject javascript", "javascript:alert(1)", false, false, false),
};

var passed = 0;
var failed = 0;

foreach (var test in cases)
{
    Check(nameof(CampusAuthRules.IsTrustedIdentityUrl), test.Name, test.Trusted,
        () => CampusAuthRules.IsTrustedIdentityUrl(test.Url));
    Check(nameof(CampusAuthRules.IsLoginUrl), test.Name, test.Login,
        () => CampusAuthRules.IsLoginUrl(test.Url));
    Check(nameof(CampusAuthRules.IsCampusServiceUrl), test.Name, test.Service,
        () => CampusAuthRules.IsCampusServiceUrl(test.Url));
}

Console.WriteLine($"AUTH RULES: {cases.Length} URL cases; {passed} passed; {failed} failed.");
Console.WriteLine("Real CampusAuthRules.cs linked; pure functions only; no NuGet packages, network, account/password/Cookie or browser-profile access.");
return failed == 0 ? 0 : 1;

void Check(string rule, string name, bool expected, Func<bool> evaluate)
{
    try
    {
        var actual = evaluate();
        if (actual == expected)
        {
            passed++;
            return;
        }
        failed++;
        Console.Error.WriteLine($"FAIL {rule}: {name}; expected {expected}, actual {actual}");
    }
    catch (Exception exception)
    {
        failed++;
        Console.Error.WriteLine($"FAIL {rule}: {name}; threw {exception.GetType().Name}: {exception.Message}");
    }
}

