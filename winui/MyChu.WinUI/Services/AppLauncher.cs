using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MyChu_WinUI.Data;
using MyChu_WinUI.Features.AcademicCalendar;
using MyChu_WinUI.Features.AcademicExams;
using MyChu_WinUI.Features.AcademicGrades;
using MyChu_WinUI.Features.CampusMap;
using MyChu_WinUI.Features.ChargingPile;
using MyChu_WinUI.Features.ClassroomUsage;
using MyChu_WinUI.Features.DormElectricity;
using MyChu_WinUI.Features.FitnessTest;
using MyChu_WinUI.Features.ManualService;
using MyChu_WinUI.Features.PlateReport;
using MyChu_WinUI.Features.PortalNotices;
using MyChu_WinUI.Features.SyllabusQuery;
using MyChu_WinUI.Features.TronclassPortal;
using MyChu_WinUI.Features.TronclassRollcall;
using MyChu_WinUI.Features.Wozaichangda;
using MyChu_WinUI.Pages;

namespace MyChu_WinUI.Services;

/// <summary>功能目录条目的统一入口：功能页与首页常用功能共用。</summary>
public static class AppLauncher
{
    public static async Task LaunchAsync(Frame frame, XamlRoot? xamlRoot, AppEntry entry)
    {
        if (entry.Id == "feature.wozaichangda")
        {
            frame.Navigate(typeof(WozaichangdaPage));
            return;
        }
        if (entry.Id == "feature.charging.pile")
        {
            frame.Navigate(typeof(ChargingPilePage));
            return;
        }
        if (entry.Id == "feature.fitness.calculator")
        {
            frame.Navigate(typeof(FitnessTestPage));
            return;
        }
        if (entry.Id == "feature.academic.grades")
        {
            frame.Navigate(typeof(GradesPage));
            return;
        }
        if (entry.Id == "feature.academic.exams")
        {
            frame.Navigate(typeof(ExamsPage));
            return;
        }
        if (entry.Id == "feature.academic.syllabus")
        {
            frame.Navigate(typeof(SyllabusPage));
            return;
        }
        if (entry.Id == "feature.academic.calendar")
        {
            frame.Navigate(typeof(CalendarPage));
            return;
        }
        if (entry.Id == "feature.campus.map")
        {
            frame.Navigate(typeof(MapPage));
            return;
        }
        if (entry.Id == "feature.portal.notices")
        {
            frame.Navigate(typeof(NoticesPage));
            return;
        }
        if (entry.Id == "feature.dorm.electricity")
        {
            frame.Navigate(typeof(DormElectricityPage));
            return;
        }
        if (entry.Id == "feature.tronclass.portal")
        {
            frame.Navigate(typeof(TronclassPortalPage));
            return;
        }
        if (entry.Id == "feature.classroom.usage")
        {
            frame.Navigate(typeof(ClassroomUsagePage));
            return;
        }
        if (entry.Id == "feature.plate.report")
        {
            frame.Navigate(typeof(PlateReportPage));
            return;
        }
        if (entry.Id == "feature.portal.personal")
        {
            frame.Navigate(typeof(MyChu_WinUI.Features.PortalPersonal.PortalPersonalPage));
            return;
        }
        if (entry.Id == "feature.zhihuishu")
        {
            frame.Navigate(typeof(MyChu_WinUI.Features.Zhihuishu.ZhihuishuPage));
            return;
        }
        if (entry.Id == "feature.chaoxing")
        {
            frame.Navigate(typeof(MyChu_WinUI.Features.Chaoxing.ChaoxingPage));
            return;
        }
        if (entry.Id == "feature.tronclass.rollcall")
        {
            frame.Navigate(typeof(RollcallPage));
            return;
        }
        if (entry.Id == "feature.second.classroom")
        {
            frame.Navigate(typeof(ManualServicePage), new ManualServiceParameter(
                entry.Name,
                "https://win.9xueqi.com/#/home",
                "try{localStorage.setItem('schoolId','10710');localStorage.setItem('schoolName','长安大学');localStorage.setItem('schoollogo','https://gytx-2ketang.oss-cn-hangzhou.aliyuncs.com/logo/changandx_logo.jpg');localStorage.setItem('fromSchool','{}');}catch(e){}"));
            return;
        }
        if (entry.Id == "feature.trusted.docs")
        {
            frame.Navigate(typeof(ManualServicePage), new ManualServiceParameter(
                entry.Name, "https://kxwdk.chd.edu.cn/index.html"));
            return;
        }
        if (entry.HasWebEntry)
        {
            frame.Navigate(typeof(WebPage), entry);
            return;
        }
        if (xamlRoot is null) return;

        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            Title = entry.Name,
            Content = entry.Id == "feature.course.space"
                ? "课程空间在手机端为 Beta，部分内容尚在调整；Windows 版暂不接入。"
                : entry.Status == "仅保留选项"
                    ? "该模块仅保留入口选项，暂不迁移。"
                    : $"{entry.Description}\n\n该模块的 WinUI 页面尚未接入。",
            CloseButtonText = "知道了",
        };
        await dialog.ShowAsync();
    }
}
