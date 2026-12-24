namespace MyChu_WinUI.Data;

/// <summary>模块入口使用的 Segoe Fluent Icons 字形。</summary>
public static class AppGlyphs
{
    public static string For(AppEntry entry) => entry.Id switch
    {
        "feature.wozaichangda" => "\uE80F",
        "feature.campus.map" => "\uE707",
        "feature.academic.exams" => "\uE787",
        "feature.academic.grades" => "\uE8A5",
        "feature.academic.syllabus" => "\uE8F2",
        "feature.academic.calendar" => "\uE787",
        "feature.academic.web" => "\uE774",
        "feature.channel.resources" => "\uE8F1",
        "feature.charging.pile" => "\uE945",
        "feature.chuxiaomai" => "\uE768",
        "feature.classroom.recording" => "\uE714",
        "feature.classroom.usage" => "\uE7C3",
        "feature.commuter.bus" => "\uE707",
        "feature.experiment.course.selection" => "\uE7BE",
        "feature.fitness.calculator" => "\uE945",
        "feature.library.opac" => "\uE8F1",
        "feature.network.self_service" => "\uE774",
        "feature.plate.report" => "\uE7C3",
        "feature.portal.notices" => "\uE7E7",
        "feature.portal.personal" => "\uE77B",
        "feature.quality.assurance" => "\uE70F",
        "feature.second.classroom" => "\uE716",
        "feature.sports.portal" => "\uE80F",
        "feature.tronclass.portal" => "\uE896",
        "feature.tronclass.mobile" => "\uE774",
        "feature.trusted.docs" => "\uE72E",
        "feature.xuexin" => "\uE72E",
        "feature.mail" => "\uE715",
        "feature.computer.clinic" => "\uE90F",
        "feature.zhihuishu" => "\uE7BE",
        "feature.chaoxing" => "\uE8F1",
        "feature.course.space" => "\uE8B7",
        "feature.dorm.electricity" => "\uE945",
        "feature.tronclass.rollcall" => "\uE7E7",
        _ => entry.Category switch
        {
            "learning" => "\uE7BE",
            "academic" => "\uE787",
            "campus" => "\uE80F",
            "life" => "\uE945",
            "development" => "\uE90F",
            _ => "\uE8A5",
        },
    };
}
