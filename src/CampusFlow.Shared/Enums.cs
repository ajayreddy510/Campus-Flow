namespace CampusFlow.Shared;

public enum UserRole { Student, Officer, Admin }

public enum DriveStatus { Draft, Open, Closed, Completed, Cancelled }

public enum JobType { FullTime, Internship, InternshipPlusFullTime }

public enum RegistrationStatus { Registered, InProgress, Selected, Rejected, Withdrawn }

/// <summary>Result recorded for a candidate at one recruitment stage.</summary>
public enum StageOutcome { Shortlisted, Cleared, Selected, Rejected, Absent }

public enum OfferStatus { Offered, Accepted, Declined, Withdrawn }

public enum AssessmentStatus { Draft, Published, Closed }

public enum QuestionType { SingleChoice, MultipleChoice, TrueFalse, Numeric, ShortText }

public enum NotificationType { General, Drive, Stage, Assessment, Broadcast, Training }

public enum CourseStatus { Draft, Published, Archived }

public enum BroadcastAudience { AllStudents, FilteredStudents, DriveRegistrants, DriveNoResponse }
