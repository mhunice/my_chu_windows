namespace MyChu_WinUI.Data;

/// <summary>模块目录元数据。</summary>
public sealed record AppEntry(string Id, string Name, string Description, string Category, string Status, string? Url = null)
{
    public string CategoryLabel => AppCatalog.CategoryLabel(Category);
    public bool HasWebEntry => !string.IsNullOrWhiteSpace(Url);
}

public static class AppCatalog
{
    public static IReadOnlyList<AppEntry> All { get; } =
    [
        new("feature.wozaichangda", "我在长大", "查看学工服务与常用事务。", "campus", "原生"),
        new("feature.campus.map", "校园地图", "搜索校区楼宇与地点。", "campus", "原生"),
        new("feature.academic.exams", "考试安排", "查询考试时间、考场与座位。", "academic", "原生"),
        new("feature.academic.grades", "成绩", "查询课程成绩、绩点与学分。", "academic", "原生"),
        new("feature.academic.syllabus", "全校排课查询", "按学期查询全校课程与上课时间。", "academic", "原生"),
        new("feature.academic.calendar", "校历", "查看教学周、节假日与校历安排。", "campus", "原生"),
        new("feature.academic.web", "教务系统", "打开教务系统网页版办理教务事项。", "academic", "Web 入口", "http://bkjw.chd.edu.cn/eams/home.action"),
        new("feature.channel.resources", "频道资料站", "浏览和下载校园学习资料。", "learning", "仅保留选项"),
        new("feature.charging.pile", "空闲充电桩", "查询空闲充电桩", "life", "原生"),
        new("feature.chuxiaomai", "广播台点歌", "", "campus", "Web 入口", "https://chuxiaomai.cyou/"),
        new("feature.classroom.recording", "课堂实录", "观看课堂直播与回放。", "learning", "Web 入口", "https://zlb.chd.edu.cn/jy-mobile-resourcemanage-ui/"),
        new("feature.classroom.usage", "空教室查询", "查询各时段空教室与指定教室占用情况。", "learning", "原生"),
        new("feature.commuter.bus", "通勤车", "查询通勤车班次与站点。", "campus", "Web 入口", "https://bus.chd.edu.cn/"),
        new("feature.experiment.course.selection", "实验选课", "实验选课与实验课表。", "academic", "Web 入口", "http://chdsyxk.chd.edu.cn/customer/index/index.html"),
        new("feature.fitness.calculator", "体测计算器", "按 2014 年修订标准估算体测总分与等级。", "academic", "原生"),
        new("feature.library.opac", "图书馆服务", "检索馆藏图书、查看借阅记录。", "learning", "Web 入口", "http://opac.chd.edu.cn/"),
        new("feature.network.self_service", "网络自服", "校园网自助服务：查询套餐、流量与在线设备。", "campus", "Web 入口", "https://wlfw.chd.edu.cn:8800/"),
        new("feature.plate.report", "违规车牌登记", "登记与查询校园违规车牌", "life", "原生"),
        new("feature.portal.notices", "通知公告", "浏览校园通知与公告，可搜索筛选。", "campus", "原生"),
        new("feature.portal.personal", "个人数据", "查看校园卡、邮箱、借阅与待办。", "campus", "原生"),
        new("feature.quality.assurance", "评教系统", "参与课程教学质量评价。", "academic", "Web 入口", "https://jxzlpj.chd.edu.cn:8080/api/manage/cas/toUrl?type=mobile"),
        new("feature.second.classroom", "第二课堂", "报名第二课堂活动。", "learning", "Web 入口", "https://win.9xueqi.com/#/home"),
        new("feature.sports.portal", "长大体育", "预约场馆、查询体测成绩与体育选课。", "academic", "Web 入口", "https://stuh5.chd.edu.cn/"),
        new("feature.tronclass.portal", "畅课课件下载", "浏览并下载畅课课程课件。", "learning", "原生"),
        new("feature.tronclass.mobile", "畅课", "打开畅课移动端，查看课程与通知。", "learning", "Web 入口", "https://mobile2.chd.edu.cn/"),
        new("feature.trusted.docs", "可信电子文档", "在线查看和开具成绩证明等电子文件。", "academic", "Web 入口", "https://kxwdk.chd.edu.cn/index.html"),
        new("feature.xuexin", "学信网", "查询学信网学籍与学历（需学信网账号）。", "campus", "Web 入口", "https://account.chsi.com.cn/passport/login"),
        new("feature.mail", "校园邮箱", "收发校园邮件。", "campus", "Web 入口", "https://mail.chd.edu.cn/static/sirius-web/"),
        new("feature.computer.clinic", "电脑义诊预约", "预约电脑义诊服务。", "campus", "Web 入口", "http://chdinfodazhituan.mikecrm.com/eIh24Dc"),
        new("feature.zhihuishu", "智慧树", "查看智慧树课程、作业与考试。", "learning", "原生"),
        new("feature.chaoxing", "学习通", "查看超星课程、作业、考试与通知。", "learning", "原生"),
        new("feature.course.space", "课程空间", "汇总课程记录与笔记。", "learning", "暂不接入"),
        new("feature.dorm.electricity", "宿舍电费", "查询宿舍电表余额与用电账单。", "life", "原生"),
        new("feature.tronclass.rollcall", "畅课签到", "查看进行中的签到并应答。", "learning", "原生"),
    ];

    public static string CategoryLabel(string category) => category switch
    {
        "learning" => "学习",
        "academic" => "教务",
        "campus" => "校园",
        "life" => "生活",
        "development" => "DEV",
        _ => "其他",
    };
}
