namespace CampusFlow.Shared;

public record StudentDashboardDto(
    string FullName, string Department, double Cgpa, bool Placed,
    int EligibleOpen, int AwaitingResponse, int ActiveApplications, int Offers,
    List<DriveSummaryDto> NeedsResponse, List<MyApplicationDto> Applications,
    List<AssessmentSummaryDto> Assessments, List<UpcomingEventDto> Upcoming, List<InterviewToBookDto> InterviewsToBook, List<OfferToAnswerDto> OffersToAnswer,
    bool MarksMissing, MarksStatus? Marks);

public record UpcomingEventDto(DateTime At, string Title, string Subtitle, string Link);

public record LabelValue(string Label, double Value);

public record DepartmentPlacementDto(string Department, int Students, int Placed);

public record DriveProgressDto(int DriveId, string Name, DriveStatus Status, DateTime Deadline, int Eligible, int Responded, int Registered, int Selected);

public record AnalyticsDto(
    int Students, int Activated, int Placed, int OpenDrives, int TotalDrives, int Registrations, int Offers, int OffersAccepted,
    double? AveragePackage, double? HighestPackage,
    List<DepartmentPlacementDto> Departments, List<LabelValue> RegistrationFunnel,
    List<DriveProgressDto> Drives, List<LabelValue> AssessmentParticipation, List<int> Years, int MarksWaiting);
