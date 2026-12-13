using System.Text;
using System.Text.Json;
using Lab05.Student;
using SharpLabs.Core;

Console.OutputEncoding = Encoding.UTF8;
if (args is ["--help"] or ["-h"])
{
    Console.WriteLine("Запуск: dotnet run --project src/Lab05.Student -- [--days N]");
    Console.WriteLine("Сначала запустите историю и шесть преподавателей или используйте run-lab05.ps1.");
    return 0;
}

try
{
    string json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "appsettings.json"));
    var config = JsonSerializer.Deserialize<StudentOptions>(json);
    if (config?.Simulation == null || config.Teachers == null)
        throw new JsonException("Проверьте разделы Simulation и Teachers в appsettings.json.");
    SimulationSettings settings = config.Simulation;
    if (args is ["--days", var value] && int.TryParse(value, out int days) && days > 0)
        settings = settings with { DayCount = days };
    else if (args.Length != 0)
        throw new ArgumentException("Ожидается --days с положительным числом дней.");

    using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
    var teachers = new HttpTeachers(client, config.Teachers);
    var simulation = new DaySimulation(teachers, new StudentHistoryStore(), new BayesianStrategy(settings), settings);

    Console.WriteLine($"Семестр {teachers.Semester}. Учебных дней: {settings.DayCount}.");
    for (int day = 1; day <= settings.DayCount; day++)
    {
        DayResult result = simulation.NextDay(out var attendance, out _);
        string skipped = string.Join(", ", Subjects.Names.Where((_, i) => !attendance[i]));
        Console.WriteLine($"День {day}. Прогулы: {(skipped.Length == 0 ? "нет" : skipped)}. " +
                          $"Общее удовольствие: {result.TotalPleasure}. Среднее в день: {result.AveragePerDay:F2}.");
        if (result.ExpelledSubject is Subject subject)
        {
            Console.WriteLine($"Студент отчислен по предмету «{Subjects.Names[(int)subject]}».");
            return 0;
        }
    }

    Console.WriteLine("Семестр завершён.");
    return 0;
}
catch (Exception ex) when (ex is ArgumentException or IOException or JsonException or InvalidOperationException)
{
    Console.Error.WriteLine($"Ошибка: {ex.Message}");
    return 1;
}

internal sealed class StudentOptions
{
    public required SimulationSettings Simulation { get; init; }
    public required Dictionary<Subject, Uri> Teachers { get; init; }
}
