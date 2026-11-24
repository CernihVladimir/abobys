using MongoDB.Driver;

namespace LmsPlatform.CoursesService;

public class CourseSeeder
{
    private readonly Db _db;
    private readonly AuthClient _auth;
    private readonly ILogger<CourseSeeder> _logger;

    public CourseSeeder(Db db, AuthClient auth, ILogger<CourseSeeder> logger)
    {
        _db = db;
        _auth = auth;
        _logger = logger;
    }

    public async Task SeedAsync(IConfiguration config)
    {
        var demo = !bool.TryParse(config["Seed:DemoData"], out var enabled) || enabled;
        if (!demo || await _db.Courses.CountDocumentsAsync(_ => true) > 0)
        {
            return;
        }

        UserInfo? teacher = null;
        UserInfo? student = null;

        for (var attempt = 0; attempt < 10; attempt++)
        {
            teacher = await _auth.GetUserByEmailAsync("teacher@lms.local");
            student = await _auth.GetUserByEmailAsync("student@lms.local");
            if (teacher is not null && student is not null)
            {
                break;
            }

            await Task.Delay(500);
        }

        if (teacher is null || student is null)
        {
            _logger.LogWarning("Демо-пользователи не найдены в AuthService, демо-курс не создан.");
            return;
        }

        var course = new Course
        {
            Title = "Основы C# и ASP.NET Core",
            Description = "Базовый курс по языку C#, ООП и созданию веб-API на ASP.NET Core.",
            TheoryContent =
                "C# — современный объектно-ориентированный язык платформы .NET.\n\n" +
                "Темы курса:\n1. Синтаксис и типы данных\n2. ООП: классы и интерфейсы\n" +
                "3. Асинхронность (async/await)\n4. ASP.NET Core Web API\n5. Работа с базами данных",
            VideoUrls = new List<string>
            {
                "https://learn.microsoft.com/ru-ru/dotnet/csharp/"
            },
            PresentationUrls = new List<string>
            {
                "https://learn.microsoft.com/ru-ru/dotnet/csharp/tour-of-csharp/"
            },
            Assignments = new List<Assignment>
            {
                new()
                {
                    Title = "Задание 1. Переменные и типы данных",
                    Description = "Напишите консольную программу, которая спрашивает имя и возраст и выводит приветствие.",
                    Deadline = DateTime.UtcNow.AddDays(14),
                    MaxPoints = 100
                },
                new()
                {
                    Title = "Задание 2. Мини-API на ASP.NET Core",
                    Description = "Создайте Web API с CRUD-операциями для сущности «Книга».",
                    Deadline = DateTime.UtcNow.AddDays(28),
                    MaxPoints = 100
                }
            },
            TeacherId = teacher.Id,
            Status = CourseStatus.Published
        };

        await _db.Courses.InsertOneAsync(course);

        await _db.Enrollments.InsertOneAsync(new Enrollment
        {
            UserId = student.Id,
            CourseId = course.Id,
            ProgressPercentage = 0
        });

        _logger.LogInformation("Demo course created.");
    }
}
