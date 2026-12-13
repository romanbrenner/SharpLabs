using Microsoft.EntityFrameworkCore;
using SharpLabs.Core;

namespace Lab04;

public sealed class SemesterSession
{
    private readonly SimulationDbContext db;
    private readonly DaySimulation simulation;

    public Semester Semester { get; }
    public bool IsFinished => Semester.Days.Count >= Semester.DayCount ||
        Semester.Days.LastOrDefault()?.IsExpelled == true;

    private SemesterSession(SimulationDbContext db, Semester semester)
    {
        this.db = db;
        Semester = semester;
        // Стратегии нужны только длительность семестра, награды и наблюдения студента.
        var settings = semester.ToSettings() with { Seed = null };
        Teacher[] teachers = semester.Rules.OrderBy(r => r.Subject).Select(r => r.ToTeacher()).ToArray();
        var random = new Random(semester.QuestionSeed);
        int randomTeachers = teachers.Count(t => t.Rule == QuestionRule.Random);
        var history = new StudentHistoryStore();
        foreach (SemesterDay day in semester.Days)
        {
            // AddDay скрывает от стратегии результаты пропущенных пар.
            history.AddDay(day.Attendance, day.Asked);
            // На каждого преподавателя со случайным правилом уходит один бросок в день.
            for (int i = 0; i < randomTeachers; i++)
                random.Next(2);
        }

        SemesterDay? last = semester.Days.LastOrDefault();
        var service = new TeacherService(teachers, random, last?.Asked);
        simulation = new DaySimulation(service, history, new BayesianStrategy(settings), settings, last?.ToResult());
    }

    public static async Task<SemesterSession> StartAsync(SimulationDbContext db, SimulationSettings settings)
    {
        Semester semester = Semester.Create(settings);
        db.Semesters.Add(semester);
        await db.SaveChangesAsync();
        return new SemesterSession(db, semester);
    }

    public static async Task<SemesterSession> ResumeAsync(SimulationDbContext db, int? id = null)
    {
        Semester? semester = await db.Semesters
            .Where(s => (id == null || s.Id == id) && !s.Days.Any(d => d.IsExpelled || d.Day >= s.DayCount))
            .OrderByDescending(s => s.Id)
            .Include(s => s.Rules)
            .Include(s => s.Days.OrderBy(d => d.Day))
            .AsSplitQuery()
            .FirstOrDefaultAsync();
        if (semester == null)
            throw new InvalidOperationException(id == null
                ? "Нет незавершённых семестров."
                : $"Семестр №{id} не найден или уже завершён.");

        return new SemesterSession(db, semester);
    }

    public async Task<DayResult> NextDayAsync()
    {
        if (IsFinished)
            throw new InvalidOperationException("Семестр уже завершён.");

        DayResult result = simulation.NextDay(out bool[] attendance, out var asked);
        Semester.Days.Add(new SemesterDay
        {
            Day = result.Day,
            TotalPleasure = result.TotalPleasure,
            ExpelledSubject = result.ExpelledSubject,
            Attendance = attendance,
            Asked = asked.ToArray()
        });
        await db.SaveChangesAsync();
        return result;
    }
}
