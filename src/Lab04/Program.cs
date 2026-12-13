using System.Text;
using Lab04;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using SharpLabs.Core;

Console.OutputEncoding = Encoding.UTF8;
if (args is [] or ["--help"] or ["-h"])
{
    Console.WriteLine("Новый семестр: dotnet run --project src/Lab04 -- new [--seed N] [--days N]");
    Console.WriteLine("Продолжить: dotnet run --project src/Lab04 -- resume [--id N] [--days N]");
    Console.WriteLine("Без --id выбирается последний незавершённый семестр.");
    Console.WriteLine("--days задаёт число дней за этот запуск без ожидания между днями.");
    return 0;
}

try
{
    if (args[0] is not ("new" or "resume"))
        throw new ArgumentException("Выберите режим new или resume. Справка по ключу --help.");

    bool startNew = args[0] == "new";
    int? seed = null, id = null, days = null;
    for (int i = 1; i < args.Length; i += 2)
    {
        if (i + 1 >= args.Length || !int.TryParse(args[i + 1], out int value))
            throw new ArgumentException($"Для {args[i]} требуется целое число.");
        switch (args[i])
        {
            case "--seed" when startNew: seed = value; break;
            case "--id" when !startNew && value > 0: id = value; break;
            case "--days" when value > 0: days = value; break;
            default: throw new ArgumentException($"Недопустимый параметр {args[i]} {value}. Справка по ключу --help.");
        }
    }

    var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
    {
        ContentRootPath = AppContext.BaseDirectory
    });
    builder.Logging.ClearProviders().AddConsole();
    string? connection = builder.Configuration.GetConnectionString("SharpLabs");
    if (string.IsNullOrWhiteSpace(connection))
        throw new InvalidOperationException("Задайте строку подключения PostgreSQL в ConnectionStrings__SharpLabs.");

    var section = builder.Configuration.GetRequiredSection("Simulation");
    int interval = section.GetValue<int>("DayIntervalSeconds");
    if (interval < 0)
        throw new ArgumentException("Интервал между днями не может быть отрицательным.");

    builder.Services.AddDbContext<SimulationDbContext>(options => options.UseNpgsql(connection));
    using IHost host = builder.Build();
    await host.StartAsync();
    using IServiceScope scope = host.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<SimulationDbContext>();
    var stopping = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
    await db.Database.MigrateAsync(stopping);

    SemesterSession session;
    if (startNew)
    {
        var settings = section.Get<SimulationSettings>() ?? throw new InvalidOperationException("Нет настроек семестра.");
        session = await SemesterSession.StartAsync(db, settings with { Seed = seed ?? settings.Seed });
    }
    else
    {
        session = await SemesterSession.ResumeAsync(db, id);
    }

    Semester semester = session.Semester;
    Console.WriteLine($"Семестр №{semester.Id}. Начальное значение генератора: {semester.Seed}.");
    if (semester.Days.LastOrDefault() is { } last)
        Console.WriteLine($"Восстановлен день {last.Day}. Общее удовольствие: {last.TotalPleasure}.");
    if (days == null)
        Console.WriteLine("Для остановки нажмите Ctrl+C.");

    for (int i = 0; i < (days ?? semester.DayCount) && !session.IsFinished; i++)
    {
        if (days == null)
            await Task.Delay(TimeSpan.FromSeconds(interval), stopping);
        stopping.ThrowIfCancellationRequested();
        // Начатый день сохраняем полностью, даже если во время записи нажали Ctrl+C.
        DayResult result = await session.NextDayAsync();
        Console.WriteLine($"День {result.Day}. Общее удовольствие: {result.TotalPleasure}. " +
                          $"Среднее удовольствие в день: {result.AveragePerDay:F2}.");
        if (result.ExpelledSubject is Subject subject)
            Console.WriteLine($"Студент отчислен по предмету «{Subjects.Names[(int)subject]}».");
    }

    Console.WriteLine(session.IsFinished ? "Семестр завершён." : $"Для продолжения используйте resume --id {semester.Id}.");
    await host.StopAsync();
    return 0;
}
catch (OperationCanceledException)
{
    Console.WriteLine("Симуляция остановлена.");
    return 0;
}
catch (Exception exception) when (exception is ArgumentException or InvalidOperationException
                                 or IOException or NpgsqlException or DbUpdateException)
{
    Console.Error.WriteLine($"Ошибка: {exception.GetBaseException().Message}");
    return 1;
}
