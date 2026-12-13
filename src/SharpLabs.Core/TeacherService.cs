namespace SharpLabs.Core;

public interface ITeacherService
{
    IReadOnlyList<bool> AskToday(IReadOnlyList<bool> attendance);
}

public sealed class TeacherService : ITeacherService
{
    private readonly Teacher[] teachers;
    private readonly Random random;
    private bool[] yesterday;

    public TeacherService(Random random)
        : this(Enumerable.Range(0, Subjects.Names.Count).Select(_ => Teacher.CreateRandom(random)).ToArray(), random)
    {
    }

    public TeacherService(IReadOnlyList<Teacher> teachers, Random random, IReadOnlyList<bool>? yesterday = null)
    {
        if (teachers.Count != Subjects.Names.Count)
            throw new ArgumentException("Количество преподавателей должно совпадать с количеством предметов.");
        if (yesterday != null && yesterday.Count != Subjects.Names.Count)
            throw new ArgumentException("Необходимы вчерашние результаты по всем предметам.", nameof(yesterday));
        this.teachers = teachers.ToArray();
        this.random = random;
        this.yesterday = yesterday?.ToArray() ?? new bool[Subjects.Names.Count];
    }

    public IReadOnlyList<bool> AskToday(IReadOnlyList<bool> attendance)
    {
        bool[] today = new bool[Subjects.Names.Count];
        for (int subject = 0; subject < today.Length; subject++)
            today[subject] = teachers[subject].WillAsk(yesterday, random);

        yesterday = today;
        return Array.AsReadOnly(today);
    }
}
