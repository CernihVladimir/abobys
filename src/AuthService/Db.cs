using MongoDB.Bson.Serialization.Conventions;
using MongoDB.Driver;

namespace LmsPlatform.AuthService;

public class Db
{
    static Db()
    {
        var pack = new ConventionPack
        {
            new CamelCaseElementNameConvention(),
            new IgnoreIfNullConvention(true)
        };

        ConventionRegistry.Register("LmsAuth", pack, _ => true);
    }

    public Db(IConfiguration config)
    {
        var client = new MongoClient(config["MongoDb:ConnectionString"] ?? "mongodb://localhost:27017");
        Database = client.GetDatabase(config["MongoDb:DatabaseName"] ?? "LmsAuth");
    }

    public IMongoDatabase Database { get; }

    public IMongoCollection<User> Users => Database.GetCollection<User>("users");

    public IMongoCollection<Role> Roles => Database.GetCollection<Role>("roles");

    public async Task InitAsync(IConfiguration config, ILogger logger)
    {
        await Users.Indexes.CreateOneAsync(new CreateIndexModel<User>(
            Builders<User>.IndexKeys.Ascending(u => u.Email),
            new CreateIndexOptions { Unique = true, Name = "ux_users_email" }));

        await SeedAsync(config, logger);
    }

    public async Task SeedAsync(IConfiguration config, ILogger logger)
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

        var adminEmail = config["Seed:AdminEmail"] ?? Environment.GetEnvironmentVariable("SEED_ADMIN_EMAIL") ?? "admin@lms.local";
        var adminPassword = config["Seed:AdminPassword"] ?? Environment.GetEnvironmentVariable("SEED_ADMIN_PASSWORD") ?? "Admin123!";
        await EnsureUserAsync(adminEmail, adminPassword, "Администратор системы", UserRole.Admin, logger);

        var demo = !bool.TryParse(config["Seed:DemoData"], out var enabled) || enabled;
        if (!demo)
        {
            return;
        }

        await EnsureUserAsync("teacher@lms.local", "Teacher123!", "Иванов Иван Иванович", UserRole.Teacher, logger);
        await EnsureUserAsync("student@lms.local", "Student123!", "Петров Пётр Петрович", UserRole.Student, logger);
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
