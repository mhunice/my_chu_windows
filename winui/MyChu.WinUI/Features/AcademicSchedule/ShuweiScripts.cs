using System.Text.Json;

namespace MyChu_WinUI.Features.AcademicSchedule;

/// <summary>
/// JavaScript snippets ported from lib/apps/academic_web/shuwei_schedule_parser.dart.
/// They run in the EAMS page that owns the current session and read its
/// existing table0 object; they do not re-request the timetable API.
/// </summary>
internal static class ShuweiScripts
{
    public const string OpenCourseTable = """
(function () {
  if (window.__mychuCourseTableRequested === true) {
    return true;
  }

  var links = document.querySelectorAll('a[href]');
  for (var i = 0; i < links.length; i++) {
    var href = String(links[i].getAttribute('href') || '');
    if (href.indexOf('/eams/courseTableForStd.action') === -1) {
      continue;
    }

    window.__mychuCourseTableRequested = true;
    links[i].click();
    return true;
  }
  return false;
})();
""";

    public const string InstallSubmitGuard = """
(function () {
  if (window.__mychuOriginalFormSubmit) {
    window.__mychuBlockSubmit = true;
    return true;
  }
  var original = HTMLFormElement.prototype.submit;
  window.__mychuOriginalFormSubmit = original;
  HTMLFormElement.prototype.submit = function () {
    if (window.__mychuBlockSubmit === true) {
      return false;
    }
    return original.apply(this, arguments);
  };
  if (window.bg &&
      window.bg.form &&
      typeof window.bg.form.submit === 'function') {
    var originalBgSubmit = window.bg.form.submit;
    window.__mychuOriginalBgSubmit = originalBgSubmit;
    window.bg.form.submit = function (form, action, target) {
      if (window.__mychuBlockSubmit === true && !target) {
        return false;
      }
      return originalBgSubmit.apply(this, arguments);
    };
  }
  window.__mychuBlockSubmit = true;
  return true;
})();
""";

    public const string PageReady = """
(function () {
  try {
    if (document.readyState !== 'complete') return false;
    if (typeof jQuery !== 'function') return false;
    if (typeof bg === 'undefined' || bg === null) return false;
    if (typeof searchTable !== 'function') return false;
    if (!document.querySelector('#courseTableType')) return false;
    if (!document.querySelector('#semesterCalendar_target')) return false;
    return true;
  } catch (error) {
    return false;
  }
})();
""";

    public const string SemesterContext = """
(function () {
  try {
  var doc = document;

  function valueOf(doc, selector) {
    var element = doc.querySelector(selector);
    return element && element.value ? String(element.value).trim() : '';
  }

  function labelOf(doc) {
    var inputs = doc.querySelectorAll('input[value]');
    for (var i = 0; i < inputs.length; i++) {
      var value = String(inputs[i].value || '').trim();
      if (value.indexOf('学年') !== -1 && value.indexOf('学期') !== -1) {
        return value;
      }
    }
    var year = valueOf(doc, '#semesterCalendar_year');
    var term = valueOf(doc, '#semesterCalendar_term');
    return (year + ' ' + term).trim();
  }

  var options = [];
  var semesterId = valueOf(doc, '#semesterCalendar_target');
  var year = valueOf(doc, '#semesterCalendar_year');
  var cells = doc.querySelectorAll('#semesterCalendar_termTb td[val]');
  for (var c = 0; c < cells.length; c++) {
    var cellId = String(cells[c].getAttribute('val') || '').trim();
    if (!cellId) continue;
    var term = String(cells[c].textContent || '').trim();
    options.push({
      id: cellId,
      label: (year && term.indexOf(year) === -1 ? year + ' ' : '') + term,
      selected: cellId === semesterId
    });
  }

  if (typeof jQuery === 'function') {
    var storedSemesters = null;
    var calendarInputs = doc.querySelectorAll('input.calendar-text');
    for (var ci = 0; ci < calendarInputs.length; ci++) {
      var candidate = jQuery(calendarInputs[ci]).data('semesters');
      if (candidate && typeof candidate === 'object') {
        storedSemesters = candidate;
        break;
      }
    }
    if (!storedSemesters) {
      var legacySemesters = jQuery('#semesterCalendar_target').data('semesters');
      if (legacySemesters && typeof legacySemesters === 'object') {
        storedSemesters = legacySemesters;
      }
    }
    if (storedSemesters && typeof storedSemesters === 'object') {
      options = [];
      var storedKeys = Object.keys(storedSemesters);
      for (var sk = 0; sk < storedKeys.length; sk++) {
        var storedList = storedSemesters[storedKeys[sk]];
        if (!storedList || !storedList.length) continue;
        for (var si = 0; si < storedList.length; si++) {
          var storedItem = storedList[si];
          if (!storedItem || !storedItem.id) continue;
          var storedId = String(storedItem.id);
          var schoolYear = String(storedItem.schoolYear || '');
          var termName = String(storedItem.name || '');
          options.push({
            id: storedId,
            label: (schoolYear && termName)
                ? schoolYear + '学年第' + termName + '学期'
                : schoolYear + termName,
            selected: storedId === semesterId
          });
        }
      }
    }
  }

  var label = labelOf(doc);
  if (semesterId || options.length > 0 || label) {
    if (options.length === 0 && semesterId) {
      options.push({id: semesterId, label: label, selected: true});
    }
    return JSON.stringify({
      semesterId: semesterId,
      semesterLabel: label,
      semesters: options
    });
  }
    return null;
  } catch (error) {
    return null;
  }
})();
""";

    public const string Table0Ready = """
(function () {
  if (window.__mychuScheduleQueryPending === true) return false;
  try {
    if (typeof table0 !== 'undefined' &&
        table0 !== null &&
        Array.isArray(table0.activities)) {
      return true;
    }
  } catch (error) {
    return false;
  }
  var frames = document.getElementsByTagName('iframe');
  for (var i = 0; i < frames.length; i++) {
    try {
      var frameTable = frames[i].contentWindow.table0;
      if (typeof frameTable !== 'undefined' &&
          frameTable !== null &&
          Array.isArray(frameTable.activities)) {
        return true;
      }
    } catch (error) {
      // Ignore cross-origin frames.
    }
  }
  return false;
})();
""";

    public const string Table0 = """
(function () {
  function save2json() {
    var rawdata = undefined;
    var mode = undefined;

    function check_page_allow() {
      try {
        rawdata = table0;
        mode = "eams";
        if (window.hasOwnProperty("unitCount")) {
          rawdata.unitCount = unitCount;
        }
        return true;
      } catch (error) {
        // Continue with window.table0 lookup.
      }

      try {
        rawdata = window.table0;
        if (window.hasOwnProperty("unitCount")) {
          rawdata.unitCount = unitCount;
        }
        if (typeof rawdata !== "undefined") {
          mode = "eams";
          return true;
        }
      } catch (error) {
        // Continue with iframe lookup.
      }

      var ifrs = document.getElementsByTagName("iframe");
      for (var i = 0; i < ifrs.length; i++) {
        try {
          rawdata = ifrs[i].contentWindow.table0;
          if (ifrs[i].contentWindow.hasOwnProperty("unitCount")) {
            rawdata.unitCount = ifrs[i].contentWindow.unitCount;
          }
          if (typeof rawdata !== "undefined") {
            mode = "eams";
            return true;
          }
        } catch (error) {
          // Ignore cross-origin frames.
        }
      }
      return false;
    }

    if (!Boolean(window.$) || !check_page_allow()) {
      return null;
    }
    if (mode !== "eams") {
      return null;
    }

    rawdata["marshalContents"] = [];
    var courseJson = JSON.stringify(rawdata);
    var targetStr = "index.js');";
    var afterIndex = courseJson.indexOf(targetStr);
    if (afterIndex !== -1) {
      courseJson = courseJson.substring(afterIndex + targetStr.length);
    }
    return courseJson;
  }

  return save2json();
})();
""";

    public static string SelectSchedule(string semesterId, bool administrativeClass = false)
    {
        var encodedSemester = JsonSerializer.Serialize(semesterId.Trim());
        var encodedKind = JsonSerializer.Serialize(
            administrativeClass ? "class" : "std");
        return """
(function () {
  var requestedSemester = __SEMESTER__;
  var requestedKind = __KIND__;
  if (!requestedSemester) return false;
  var kind = document.querySelector('#courseTableType');
  var target = document.querySelector(
    '#semesterCalendar_target, input[name="semester.id"]'
  );
  if (!kind || !target) return false;
  kind.value = requestedKind;
  if (kind.value !== requestedKind) return false;
  target.value = requestedSemester;
  if (typeof searchTable === 'function') {
    window.__mychuScheduleQueryPending = true;
    jQuery(document).off('ajaxComplete.mychuSchedule');
    jQuery(document).on(
      'ajaxComplete.mychuSchedule',
      function (event, xhr, settings) {
        var url = String((settings && settings.url) || '');
        if (url.indexOf('courseTableForStd!courseTable.action') === -1) {
          return;
        }
        var data = settings && settings.data;
        var matches = false;
        if (typeof data === 'string') {
          matches = data.indexOf('setting.kind=' + requestedKind) !== -1;
        } else if (data && typeof data === 'object') {
          matches = String(data['setting.kind'] || '') === requestedKind;
        }
        if (matches) window.__mychuScheduleQueryPending = false;
      }
    );
    try {
      if (typeof table0 !== 'undefined') table0 = null;
    } catch (error) {}
    var frames = document.getElementsByTagName('iframe');
    for (var i = 0; i < frames.length; i++) {
      try {
        if (typeof frames[i].contentWindow.table0 !== 'undefined') {
          frames[i].contentWindow.table0 = null;
        }
      } catch (error) {}
    }
    searchTable();
    return true;
  }
  return false;
})();
""".Replace("__SEMESTER__", encodedSemester)
            .Replace("__KIND__", encodedKind);
    }
}
