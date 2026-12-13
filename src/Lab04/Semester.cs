using SharpLabs.Core;

namespace Lab04;

public sealed class Semester
{
    public int Id { get; private set; }
    public int DayCount { get; init; }
    public int SkipPleasure { get; init; }
    public int PiePleasure { get; init; }
    public int Seed { get; init; }
    public int QuestionSeed { get; init; }
    public List<TeacherRule> Rules { get; init; } = [];
    public List<SemesterDay> Days { get; } = [];

    public SimulationSettings ToSettings() => new()
    {
        DayCount = DayCount,
        SkipPleasure = SkipPleasure,
        PiePleasure = PiePleasure,
        Seed = Seed
    };

    public static Semester Create(SimulationSettings settings)
    {
        settings.Validate();
        int seed = settings.Seed ?? Random.Shared.Next();
        var random = new Random(seed);
        var rules = new List<TeacherRule>();
        for (int i = 0; i < Subjects.Names.Count; i++)
        {
            Teacher teacher = Teacher.CreateRandom(random);
            rules.Add(new TeacherRule
            {
                Subject = (Subject)i,
                Rule = teacher.Rule,
                SubjectA = teacher.SubjectA,
                SubjectB = teacher.SubjectB
            });
        }

        return new Semester
        {
            DayCount = settings.DayCount,
            SkipPleasure = settings.SkipPleasure,
            PiePleasure = settings.PiePleasure,
            Seed = seed,
            QuestionSeed = random.Next(),
            Rules = rules
        };
    }
}

public sealed class TeacherRule
{
    public int SemesterId { get; private set; }
    public Subject Subject { get; init; }
    public QuestionRule Rule { get; init; }
    public Subject SubjectA { get; init; }
    public Subject SubjectB { get; init; }

    public Teacher ToTeacher() => new(Rule, SubjectA, SubjectB);
}

public sealed class SemesterDay
{
    public int SemesterId { get; private set; }
    public int Day { get; init; }
    public long TotalPleasure { get; init; }
    public Subject? ExpelledSubject { get; init; }
    public bool IsExpelled { get; private set; }
    public required bool[] Attendance { get; init; }
    public required bool[] Asked { get; init; }

    public DayResult ToResult() => new(Day, TotalPleasure, ExpelledSubject);
}
