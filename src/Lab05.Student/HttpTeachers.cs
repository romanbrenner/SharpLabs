using System.Text.Json;
using SharpLabs.Core;

namespace Lab05.Student;

public sealed class HttpTeachers : ITeacherService
{
    private readonly HttpClient client;
    private readonly Uri[] addresses = new Uri[Subjects.Names.Count];
    private int day;

    public Guid Semester { get; } = Guid.NewGuid();

    public HttpTeachers(HttpClient client, IReadOnlyDictionary<Subject, Uri> teachers)
    {
        this.client = client;
        for (int i = 0; i < addresses.Length; i++)
        {
            if (!teachers.TryGetValue((Subject)i, out Uri? address) || address is not { IsAbsoluteUri: true }
                || address.Scheme is not ("http" or "https"))
                throw new ArgumentException($"Проверьте адрес преподавателя по предмету «{Subjects.Names[i]}».");
            addresses[i] = address;
        }
    }

    public IReadOnlyList<bool> AskToday(IReadOnlyList<bool> attendance)
    {
        int nextDay = day + 1;
        var asked = new bool[addresses.Length];
        // Запрашиваем все предметы, включая пропущенные пары.
        for (int i = 0; i < addresses.Length; i++)
        {
            var url = new Uri(addresses[i], $"/lessons/{Semester}/{nextDay}/{(Subject)i}?attended={attendance[i]}");
            using var request = new HttpRequestMessage(HttpMethod.Post, url);
            try
            {
                using var response = client.Send(request);
                response.EnsureSuccessStatusCode();
                using var stream = response.Content.ReadAsStream();
                asked[i] = JsonSerializer.Deserialize<bool>(stream);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                throw new InvalidOperationException(
                    $"День {nextDay}, предмет «{Subjects.Names[i]}». Ошибка запроса к {addresses[i]} — {ex.Message}", ex);
            }
        }

        day = nextDay;
        return asked;
    }
}
