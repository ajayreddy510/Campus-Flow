using System.Globalization;
using CampusFlow.Shared;
using Microsoft.AspNetCore.Components;

namespace CampusFlow.Web.Core;

public record Toast(int Id, string Message, bool IsError);

public class ToastService
{
    private int _next;
    public List<Toast> Items { get; } = [];
    public event Action? Changed;

    public void Success(string message) => Show(message, false);
    public void Error(string message) => Show(message, true);
    public void Dismiss(int id) { Items.RemoveAll(t => t.Id == id); Changed?.Invoke(); }

    private async void Show(string message, bool error)
    {
        var toast = new Toast(++_next, message, error);
        Items.Add(toast);
        Changed?.Invoke();
        await Task.Delay(error ? 8000 : 4500);
        Dismiss(toast.Id);
    }
}

/// <summary>Unread count shared by the bell and the notifications page.</summary>
public class InboxState
{
    public int Unread { get; private set; }
    public event Action? Changed;
    public void Set(int unread) { Unread = unread; Changed?.Invoke(); }
}

/// <summary>Shared loading, saving and error handling for pages.</summary>
public abstract class PageBase : ComponentBase
{
    [Inject] protected ApiClient Api { get; set; } = null!;
    [Inject] protected ToastService Toasts { get; set; } = null!;
    [Inject] protected NavigationManager Nav { get; set; } = null!;

    protected bool Loading { get; private set; } = true;
    protected bool Busy { get; private set; }
    protected string? LoadError { get; private set; }

    /// <summary>Fetches page data; a failure is shown in place with a retry.</summary>
    protected async Task Load(Func<Task> work)
    {
        (Loading, LoadError) = (true, null);
        try { await work(); }
        catch (ApiError ex) { LoadError = ex.Message; }
        finally { Loading = false; StateHasChanged(); }
    }

    /// <summary>Runs a user action; a failure is shown as a message and returns false.</summary>
    protected async Task<bool> Run(Func<Task> work, string? success = null)
    {
        if (Busy) return false;
        Busy = true;
        try
        {
            await work();
            if (success != null) Toasts.Success(success);
            return true;
        }
        catch (ApiError ex) { Toasts.Error(ex.Message); return false; }
        finally { Busy = false; StateHasChanged(); }
    }
}

/// <summary>Turns values into the words shown on screen.</summary>
public static class Fmt
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");

    public static string When(DateTime? utc) => utc == null ? "To be announced" : utc.Value.ToLocalTime().ToString("ddd d MMM, h:mm tt", En);
    public static string Day(DateTime? utc) => utc == null ? "To be announced" : utc.Value.ToLocalTime().ToString("d MMM yyyy", En);

    public static string Day(DateOnly? date) => date == null ? "To be announced" : date.Value.ToString("d MMM yyyy", En);
    public static string Time(DateTime utc) => utc.ToLocalTime().ToString("h:mm tt", En);
    /// <summary>Takes a date that is already local.</summary>
    public static string Weekday(DateTime local) => local.ToString("dddd d MMMM", En);

    public static string Ago(DateTime utc)
    {
        var d = DateTime.UtcNow - utc;
        return d.TotalMinutes < 1 ? "just now" : d.TotalHours < 1 ? $"{(int)d.TotalMinutes} min ago" : d.TotalDays < 1 ? $"{(int)d.TotalHours} h ago" : d.TotalDays < 7 ? $"{(int)d.TotalDays} d ago" : Day(utc);
    }

    public static string Left(DateTime utc)
    {
        var d = utc - DateTime.UtcNow;
        return d <= TimeSpan.Zero ? "Closed" : d.TotalHours < 1 ? $"{Math.Max(1, (int)d.TotalMinutes)} min left" : d.TotalHours < 48 ? $"{(int)d.TotalHours} h left" : $"{(int)d.TotalDays} days left";
    }

    public static string Pay(double? lpa, double? stipend)
    {
        var parts = new List<string>();
        if (lpa != null) parts.Add($"₹{lpa.Value.ToString("0.##", En)} LPA");
        if (stipend != null) parts.Add($"₹{stipend.Value.ToString("N0", En)}/month");
        return parts.Count == 0 ? "Not disclosed" : string.Join(" + ", parts);
    }

    /// <summary>A student's mark. Zero means the college has not added it.</summary>
    public static string Mark(double v, string unit = "") => v == 0 ? "Not added" : Num(v) + unit;
    public static string Num(double v) => v.ToString("0.##", En);
    public static string Plural(int n, string one, string? many = null) => n == 1 ? $"1 {one}" : $"{n} {many ?? one + "s"}";

    /// <summary>A place in a video, such as 3:05 or 1:02:09.</summary>
    public static string Clock(int seconds) => TimeSpan.FromSeconds(seconds).ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss", En);
    public static string Length(int seconds) => seconds < 3600 ? $"{Math.Max(1, seconds / 60)} min" : $"{seconds / 3600} h {seconds % 3600 / 60} min";

    public static string Name(JobType t) => t switch { JobType.FullTime => "Full time", JobType.Internship => "Internship", _ => "Internship + full time" };
    public static string Name(RegistrationStatus s) => s == RegistrationStatus.InProgress ? "In progress" : s.ToString();
    public static string Name(QuestionType t) => t switch
    {
        QuestionType.SingleChoice => "One correct answer", QuestionType.MultipleChoice => "Several correct answers", QuestionType.TrueFalse => "True or false", QuestionType.Numeric => "Number", _ => "Short text"
    };

    public static string Tone(DriveStatus s) => s switch { DriveStatus.Open => "good", DriveStatus.Draft => "muted", DriveStatus.Cancelled => "bad", DriveStatus.Completed => "info", _ => "warn" };
    public static string Tone(RegistrationStatus s) => s switch { RegistrationStatus.Selected => "good", RegistrationStatus.Rejected => "bad", RegistrationStatus.Withdrawn => "muted", _ => "info" };
    public static string Tone(OfferStatus s) => s switch { OfferStatus.Accepted => "good", OfferStatus.Offered => "warn", OfferStatus.Declined => "bad", _ => "muted" };
    public static string Tone(StageOutcome s) => s switch { StageOutcome.Selected or StageOutcome.Cleared => "good", StageOutcome.Rejected or StageOutcome.Absent => "bad", _ => "info" };
    public static string Tone(CourseStatus s) => s switch { CourseStatus.Published => "good", CourseStatus.Draft => "muted", _ => "warn" };
    public static string Tone(AssessmentStatus s) => s switch { AssessmentStatus.Published => "good", AssessmentStatus.Draft => "muted", _ => "warn" };
}
