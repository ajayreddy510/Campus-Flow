using System.Text.RegularExpressions;

namespace CampusFlow.Api.Core;

/// <summary>
/// Finds known skills in plain text. Each entry is the name shown, then other spellings.
/// A leading "=" means the spelling only counts with exactly these capitals, for names that are also everyday words.
/// </summary>
public static class SkillCatalog
{
    private static readonly string[] Entries =
    [
        "C#|C Sharp|CSharp", ".NET|dotnet|ASP.NET|ASP.NET Core|.NET Core", "Java|Core Java|J2EE", "Python", "JavaScript|JS|ES6", "TypeScript", "C++|CPP", "PHP", "Ruby|Ruby on Rails", "Kotlin", "=Swift|SwiftUI", "=Rust", "Golang|Go language", "Scala", "MATLAB",
        "C programming|C language|Embedded C", "R programming|RStudio", "HTML|HTML5", "CSS|CSS3|Sass|SCSS", "React|React.js|ReactJS", "Angular|AngularJS", "Vue.js|Vue|VueJS", "Next.js|NextJS", "Node.js|Node|NodeJS", "Express.js|ExpressJS", "Bootstrap", "Tailwind CSS|Tailwind", "jQuery", "Blazor",
        "Spring Boot|Spring Framework|Spring MVC", "Hibernate", "Django", "Flask", "FastAPI", "Laravel", "REST APIs|REST API|RESTful|REST services|Web API", "GraphQL", "Microservices|Microservice",
        "SQL|T-SQL|PL/SQL", "MySQL", "PostgreSQL|Postgres", "SQL Server|MSSQL|MS SQL", "Oracle|Oracle DB", "MongoDB|Mongo", "Redis", "NoSQL", "Entity Framework|EF Core", "Firebase",
        "AWS|Amazon Web Services", "Azure|Microsoft Azure", "Google Cloud|GCP", "Docker", "Kubernetes|K8s", "Terraform", "Jenkins", "CI/CD|Continuous integration", "DevOps", "Linux|Unix", "Git|GitHub|GitLab", "Bash|Shell scripting",
        "Machine learning", "Deep learning", "NLP|Natural language processing", "Computer vision|OpenCV", "TensorFlow", "PyTorch", "scikit-learn|sklearn", "Pandas", "NumPy", "Generative AI|GenAI|LLM|LLMs", "Data analysis|Data analytics", "Data visualisation|Data visualization", "Statistics",
        "Power BI|PowerBI", "Tableau", "=Excel|MS Excel|Microsoft Excel", "Hadoop", "=Spark|Apache Spark|PySpark", "Kafka", "ETL", "Data structures|DSA", "Algorithms|Algorithm", "OOP|Object-oriented programming|Object oriented programming|OOPs", "System design", "Operating systems", "Computer networks|Networking|TCP/IP|CCNA",
        "Selenium", "Manual testing|Software testing", "Automation testing|Test automation", "JUnit", "Postman", "Jira", "Agile|Scrum", "Figma", "UI/UX|UX design|UI design", "Android|Android Studio", "iOS", "Flutter", "React Native", "Cybersecurity|Cyber security|Information security", "Penetration testing|Ethical hacking", "Blockchain", "Salesforce", "SAP", "ServiceNow",
        "Embedded systems|Embedded", "VLSI", "Verilog|SystemVerilog", "VHDL", "FPGA", "PCB design|Altium", "Arduino", "Raspberry Pi", "IoT|Internet of Things", "Microcontrollers|Microcontroller", "PLC", "SCADA", "Simulink", "LabVIEW", "Power systems", "Signal processing|DSP",
        "AutoCAD", "SolidWorks", "CATIA", "ANSYS", "Creo", "GD&T", "CNC", "Thermodynamics", "Six Sigma", "Lean manufacturing", "STAAD Pro|STAAD.Pro", "Revit", "ETABS", "Primavera", "Quantity surveying", "Estimation",
        "Communication skills|Communication", "Teamwork|Team player", "Leadership", "Problem solving|Problem-solving", "Project management", "Digital marketing", "SEO", "Financial analysis", "Accounting|Tally"
    ];

    private static readonly (string Name, Regex Find)[] Skills = Entries.Select(e =>
    {
        var names = e.Split('|');
        var exact = names[0].StartsWith('=');
        if (exact) names[0] = names[0][1..];
        // \b does not work around "C#", "C++" or ".NET", so the edges are spelled out. "React" still matches at the end of a sentence.
        var any = string.Join("|", names.OrderByDescending(n => n.Length).Select(n => (exact ? "" : "(?i:") + Regex.Escape(n).Replace("\\ ", "\\s+") + (exact ? "" : ")")));
        return (names[0], new Regex($@"(?<![\w#+.]|(?<=\w)-)(?:{any})(?![\w#+]|\.\w|-\w)", RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromSeconds(1)));
    }).ToArray();

    public static List<string> Find(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var found = Skills.Where(s => s.Find.IsMatch(text)).Select(s => s.Name).ToList();
        // "React Native" is its own skill, so on its own it does not also ask for React.
        if (found.Contains("React Native") && !Skills.First(s => s.Name == "React").Find.IsMatch(Regex.Replace(text, @"React\s+Native", "", RegexOptions.IgnoreCase))) found.Remove("React");
        return found;
    }

    /// <summary>Reads a typed list such as "c, sql, excel", where a single letter or lower-case word can only be a skill.</summary>
    public static List<string> FindInList(string? list)
    {
        var parts = (list ?? "").Split([',', ';', '\n', '|', '/'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var exact = parts.Select(p => p.ToLowerInvariant() switch { "c" => "C programming", "r" => "R programming", "go" => "Golang", "excel" => "Excel", "spark" => "Spark", "swift" => "Swift", "rust" => "Rust", "spring" => "Spring Boot", "ml" => "Machine learning", _ => "" }).Where(n => n.Length > 0);
        return Find(list).Union(exact).ToList();
    }
}
