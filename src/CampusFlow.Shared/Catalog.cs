namespace CampusFlow.Shared;

/// <summary>Fixed lists used by both the API and the UI.</summary>
public static class Catalog
{
    public static readonly string[] Departments =
        ["CSE", "IT", "ECE", "EEE", "MECH", "CIVIL", "AI & DS", "AI", "DS", "ML", "BIOTECH", "MBA", "MCA"];

    public static readonly string[] Programs = ["B.Tech", "B.E.", "M.Tech", "M.E.", "MBA", "MCA"];

    public static readonly string[] DefaultStages =
        ["Online assessment", "Technical interview", "HR interview"];

    public static readonly TrainingTopic[] TrainingTopics =
        [new("aptitude", "Aptitude and reasoning"), new("hr", "HR and communication"), new("dsa", "Data structures and algorithms"), new("dotnet", "C#, .NET and OOP"),
         new("dbms", "Databases and SQL"), new("web", "Web and systems"), new("other", "Other")];

    public static string TopicName(string id) => TrainingTopics.FirstOrDefault(t => t.Id == id)?.Name ?? "Other";
}
