using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Conventions;
using MongoDB.Driver;

namespace LmsPlatform;

public class Db
{
    static Db()
    {
        var pack = new ConventionPack
        {
            new CamelCaseElementNameConvention(),
            new IgnoreIfNullConvention(true)
        };

        ConventionRegistry.Register("LmsPlatform", pack, _ => true);
    }

    public Db(IConfiguration config)
    {
        var client = new MongoClient(config["MongoDb:ConnectionString"] ?? "mongodb://localhost:27017");
        Database = client.GetDatabase(config["MongoDb:DatabaseName"] ?? "LmsPlatform");
    }

    public IMongoDatabase Database { get; }

    public IMongoCollection<User> Users => Database.GetCollection<User>("users");

    public IMongoCollection<Course> Courses => Database.GetCollection<Course>("courses");

    public IMongoCollection<Enrollment> Enrollments => Database.GetCollection<Enrollment>("enrollments");

    public IMongoCollection<Submission> Submissions => Database.GetCollection<Submission>("submissions");

    public IMongoCollection<Notification> Notifications => Database.GetCollection<Notification>("notifications");

    public IMongoCollection<Role> Roles => Database.GetCollection<Role>("roles");

    public async Task InitAsync(IConfiguration config, ILogger logger)
    {
        await Users.Indexes.CreateOneAsync(new CreateIndexModel<User>(
            Builders<User>.IndexKeys.Ascending(u => u.Email),
            new CreateIndexOptions { Unique = true, Name = "ux_users_email" }));

        await Enrollments.Indexes.CreateOneAsync(new CreateIndexModel<Enrollment>(
            Builders<Enrollment>.IndexKeys.Ascending(e => e.UserId).Ascending(e => e.CourseId),
            new CreateIndexOptions { Unique = true, Name = "ux_enrollments_user_course" }));

        await Submissions.Indexes.CreateOneAsync(new CreateIndexModel<Submission>(
            Builders<Submission>.IndexKeys.Ascending(s => s.AssignmentId).Ascending(s => s.StudentId),
            new CreateIndexOptions { Unique = true, Name = "ux_submissions_assignment_student" }));

        await SeedAsync(config, logger);
    }

    private async Task SeedAsync(IConfiguration config, ILogger logger)
    {
        var roles = new (string Name, string Description, string[] Permissions)[]
        {
            ("Admin", "Управление пользователями, ролями и курсами.", new[] { "users.manage", "courses.moderate" }),
            ("Teacher", "Создание курсов и проверка решений.", new[] { "courses.manage", "submissions.review" }),
            ("Student", "Запись на курсы и выполнение заданий.", new[] { "courses.view", "assignments.submit" })
        };

        foreach (var role in roles)
        {
            if (!await Roles.Find(r => r.Name == role.Name).AnyAsync())
            {
                await Roles.InsertOneAsync(new Role
                {
                    Name = role.Name,
                    Description = role.Description,
                    Permissions = role.Permissions.ToList()
                });
            }
        }

        var adminEmail = config["Seed:AdminEmail"] ?? "admin@lms.local";
        var adminPassword = config["Seed:AdminPassword"] ?? "Admin123!";
        await EnsureUserAsync(adminEmail, adminPassword, "Администратор системы", UserRole.Admin, logger);

        var demo = !bool.TryParse(config["Seed:DemoData"], out var enabled) || enabled;
        if (!demo)
        {
            return;
        }

        var teacher = await EnsureUserAsync("teacher@lms.local", "Teacher123!", "Иванов Иван Иванович", UserRole.Teacher, logger);
        var student = await EnsureUserAsync("student@lms.local", "Student123!", "Петров Пётр Петрович", UserRole.Student, logger);

        if (await Courses.CountDocumentsAsync(_ => true) > 0)
        {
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

        await Courses.InsertOneAsync(course);

        await Enrollments.InsertOneAsync(new Enrollment
        {
            UserId = student.Id,
            CourseId = course.Id,
            ProgressPercentage = 0
        });

        logger.LogInformation("Demo course created.");
    }

    private async Task<User> EnsureUserAsync(string email, string password, string fullName, UserRole role, ILogger logger)
    {
        var normalized = email.Trim().ToLowerInvariant();
        var user = await Users.Find(u => u.Email == normalized).FirstOrDefaultAsync();
        if (user is not null)
        {
            return user;
        }

        user = new User
        {
            Email = normalized,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(password),
            FullName = fullName,
            Role = role
        };

        await Users.InsertOneAsync(user);
        logger.LogInformation("Seeded user {Email}.", normalized);
        return user;
    }
}