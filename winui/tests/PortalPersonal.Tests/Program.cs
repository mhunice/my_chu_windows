// Synthetic test fixtures only; no personal account or financial data.
using System.Text.Json;
using MyChu_WinUI.Features.PortalPersonal;

var count = 0;
void Check(bool actual, string name)
{
    if (!actual) throw new Exception("FAIL " + name);
    count++;
}
JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

// page view cards (cardLayout is a nested JSON string)
var pageView = Json("""
{"errcode":0,"data":{"pageContext":{"pageInfoEntity":{"cardLayout":"[{\"cardId\":\"CUS_CARD_CHU_PERSONALDATA\",\"cardWid\":\"8731199331630359\",\"children\":[{\"cardId\":\"CUS_CARD_CHU_TODOTASK\",\"cardWid\":\"111\"}]}]"}}}}
""");
var cards = PortalPersonalParser.ParsePageCards(pageView);
Check(cards.Count == 2, "page cards count");
Check(cards.ContainsKey("CUS_CARD_CHU_PERSONALDATA"), "personal card found");
Check(cards.ContainsKey("CUS_CARD_CHU_TODOTASK"), "todo card found");
Check(PortalPersonalParser.Text(cards["CUS_CARD_CHU_PERSONALDATA"], "cardWid") == "8731199331630359", "personal card wid");

// seeds + selection
var seedsRoot = Json("""
{"code":0,"data":[
 {"wid":"eb825a9112134b5985b7070e7a326896","title":"校园卡","mainInfo":"余额","subInfo":"100.00","needRetrieve":true,"extraInfo":{"a":1}},
 {"wid":"ab21f2c2049f509813146b066e1a5d7e","title":"邮箱","mainInfo":"0封新邮件","subInfo":"账号：sample@example.invalid","needRetrieve":"0"},
 {"wid":"x1","title":"未知","mainInfo":"m","needRetrieve":false}
]}
""");
var seeds = PortalPersonalParser.ParsePersonalSeeds(seedsRoot);
Check(seeds.Count == 3, "seeds count");
Check(seeds[0].NeedRetrieve, "needRetrieve true");
Check(!seeds[1].NeedRetrieve, "needRetrieve string 0");
var selected = PortalPersonalParser.SelectPersonalDataSeeds(seeds);
Check(selected.Count == 2, "selected known seeds");
Check(selected[PortalInfoKind.CampusCard].Id == "eb825a9112134b5985b7070e7a326896", "campus card seed");
Check(selected[PortalInfoKind.Email].Title == "邮箱", "email seed");
var libraryTitle = PortalPersonalParser.SelectPersonalDataSeeds(
    [new PortalPersonalDataSeed("no-id", "图书借阅", default, "", "", false)]);
Check(libraryTitle.ContainsKey(PortalInfoKind.Library), "title fallback");

// detail
var detail = Json("""
{"errcode":0,"data":{"title":"校园卡","mainInfo":"余额 100.00 元","subInfo":"100.00"}}
""");
var info = PortalPersonalParser.ParsePersonalInfo(detail, PortalInfoKind.CampusCard);
Check(info.MainInfo == "余额 100.00 元" && info.SubInfo == "100.00", "detail fields");
Check(info.HomeValue == "100.00", "home value uses subInfo for card");
Check(info.HomeLabel == "余额", "home label card");

// email home value uses mainInfo numbers
var emailInfo = new PortalPersonalInfo(PortalInfoKind.Email, "邮箱", "0封新邮件", "账号：sample@example.invalid");
Check(emailInfo.HomeValue == "0", "email home value mainInfo");
Check(emailInfo.HomeLabel == "封未读", "email home label");
Check(new PortalPersonalInfo(PortalInfoKind.Email, "邮箱", "暂无邮件", "").HomeValue == "—", "email numeric fallback");

// task center summary
var task = Json("""
{"errcode":0,"data":{"taskInfo":[{"todoCount":"3","doneCount":2},{"todoCount":"1","doneCount":"0"}]}}
""");
var summary = PortalPersonalParser.ParseTaskCenterSummary(task);
Check(summary.MainInfo == "待办 4 项", "task center todo sum");
Check(summary.SubInfo == "已办 2 项", "task center done sum");
var emptyTask = Json("""{"errcode":0,"data":{"taskInfo":[]}}""");
Check(PortalPersonalParser.ParseTaskCenterSummary(emptyTask).MainInfo == "暂无待办任务", "task center empty");

// task center card wid
var config = Json("""{"code":0,"data":"{\"mytask\":\"999\"}"}""");
Check(PortalPersonalParser.ParseTaskCenterCardWid(config) == "999", "task center card wid");

// identity
var loginUser = Json("""
{"errcode":0,"data":{"userAccount":"0000000000","realName":"测试用户","categoryName":"学生/本科生"}}
""");
var identity = PortalPersonalParser.ParseIdentity(loginUser);
Check(identity.Uid == "0000000000", "identity uid");
Check(identity.Identity == "本科生", "identity category");
Check(identity.Name == "测试用户", "identity name");

// authentication failures
try
{
    PortalPersonalParser.ThrowIfFailed(Json("""{"errcode":1,"errmsg":"未登录"}"""));
    Check(false, "auth errcode");
}
catch (PortalAuthenticationException)
{
    Check(true, "auth errcode");
}
try
{
    PortalPersonalParser.ThrowIfFailed(Json("""{"code":1,"msg":"系统繁忙"}"""));
    Check(false, "api code");
}
catch (PortalApiException error)
{
    Check(error.Message == "系统繁忙", "api code");
}
Check(PortalPersonalParser.LooksLikeAuthenticationPage("<html>统一身份认证</html>"), "auth page");
Check(!PortalPersonalParser.LooksLikeAuthenticationPage("{\"errcode\":0}"), "json not auth page");

Console.WriteLine($"PORTAL PERSONAL PARSER: {count} passed");
