using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using MongoDB.Bson;
using MongoDB.Driver;

namespace LmsPlatform.AuthService;

public static class AuthEndpoints
{
    public static void MapAuth(RouteGroupBuilder api)
    {
        Action<AuthorizationPolicyBuilder> admin = p => p.RequireRole("Admin");

        api.MapPost("/auth/register", async (RegisterRequest req, Db db, NotificationClient notifications, JwtTokenService tokens) =>
        {
            var error = AuthHelpers.ValidateUser(req.FullName, req.Email, req.Password);
            if (error is not null)
            {
                return Results.BadRequest(new { message = error });
            }

            if (req.Role == UserRole.Admin)
            {
                return Results.BadRequest(new { message = "Регистрация администратора недоступна." });
            }

            var email = req.Email!.Trim().ToLowerInvariant();
            if (await db.Users.Find(u => u.Email == email).AnyAsync())
            {
                return Results.BadRequest(new { message = "Пользователь с таким email уже существует." });
            }

            var user = new User
            {
                Email = email,
                FullName = req.FullName!.Trim(),
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(req.Password!),
                Role = req.Role
            };

            await db.Users.InsertOneAsync(user);
            await notifications.NotifyAsync(user.Id, $"Добро пожаловать, {user.FullName}! Аккаунт создан.", "account");

            return Results.Ok(tokens.AuthResponse(user));
        });

        api.MapPost("/auth/login", async (LoginRequest req, Db db, JwtTokenService tokens) =>
        {
            if (string.IsNullOrWhiteSpace(req.Email) || string.IsNullOrWhiteSpace(req.Password))
            {
                return Results.BadRequest(new { message = "Введите email и пароль." });
            }

            var email = req.Email.Trim().ToLowerInvariant();
            var user = await db.Users.Find(u => u.Email == email).FirstOrDefaultAsync();

            if (user is null || !BCrypt.Net.BCrypt.Verify(req.Password, user.PasswordHash))
            {
                return Results.Json(new { message = "Неверный email или пароль." }, statusCode: 401);
            }

            return Results.Ok(tokens.AuthResponse(user));
        });

        api.MapGet("/auth/me", async (ClaimsPrincipal user, Db db) =>
        {
            var current = await db.Users.Find(u => u.Id == AuthHelpers.UserId(user)).FirstOrDefaultAsync();
            return current is null
                ? Results.NotFound(new { message = "Пользователь не найден." })
                : Results.Ok(AuthHelpers.UserView(current));
        }).RequireAuthorization();

        api.MapGet("/admin/users", async (UserRole? role, string? search, Db db) =>
        {
            var filter = Builders<User>.Filter.Empty;

            if (role.HasValue)
            {
                filter &= Builders<User>.Filter.Eq(u => u.Role, role.Value);
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                var regex = new BsonRegularExpression(Regex.Escape(search.Trim()), "i");
                filter &= Builders<User>.Filter.Or(
                    Builders<User>.Filter.Regex(u => u.FullName, regex),
                    Builders<User>.Filter.Regex(u => u.Email, regex));
            }

            var users = await db.Users.Find(filter).SortByDescending(u => u.CreatedAt).ToListAsync();
            return Results.Ok(users.Select(AuthHelpers.UserView).ToList());
        }).RequireAuthorization(admin);

        api.MapPost("/admin/users", async (CreateUserRequest req, Db db, NotificationClient notifications) =>
        {
            var error = AuthHelpers.ValidateUser(req.FullName, req.Email, req.Password);
            if (error is not null)
            {
                return Results.BadRequest(new { message = error });
            }

            var email = req.Email!.Trim().ToLowerInvariant();
            if (await db.Users.Find(u => u.Email == email).AnyAsync())
            {
                return Results.BadRequest(new { message = "Пользователь с таким email уже существует." });
            }

            var user = new User
            {
                Email = email,
                FullName = req.FullName!.Trim(),
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(req.Password!),
                Role = req.Role
            };

            await db.Users.InsertOneAsync(user);
            await notifications.NotifyAsync(user.Id, $"Добро пожаловать, {user.FullName}! Аккаунт создан.", "account");

            return Results.Created($"/api/admin/users/{user.Id}", AuthHelpers.UserView(user));
        }).RequireAuthorization(admin);

        api.MapPut("/admin/users/{id:guid}", async (Guid id, UpdateUserRequest req, Db db) =>
        {
            var user = await db.Users.Find(u => u.Id == id).FirstOrDefaultAsync();
            if (user is null)
            {
                return Results.NotFound(new { message = "Пользователь не найден." });
            }

            if (!string.IsNullOrWhiteSpace(req.FullName))
            {
                user.FullName = req.FullName.Trim();
            }

            if (!string.IsNullOrWhiteSpace(req.Email))
            {
                var email = req.Email.Trim().ToLowerInvariant();
                if (await db.Users.Find(u => u.Email == email && u.Id != id).AnyAsync())
                {
                    return Results.BadRequest(new { message = "Пользователь с таким email уже существует." });
                }

                user.Email = email;
            }

            if (!string.IsNullOrWhiteSpace(req.Password))
            {
                if (req.Password.Length < 6)
                {
                    return Results.BadRequest(new { message = "Пароль должен содержать минимум 6 символов." });
                }

                user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(req.Password);
            }

            await db.Users.ReplaceOneAsync(u => u.Id == id, user);
            return Results.Ok(AuthHelpers.UserView(user));
        }).RequireAuthorization(admin);

        api.MapPut("/admin/users/{id:guid}/role", async (Guid id, RoleRequest req, Db db, NotificationClient notifications) =>
        {
            var user = await db.Users.Find(u => u.Id == id).FirstOrDefaultAsync();
            if (user is null)
            {
                return Results.NotFound(new { message = "Пользователь не найден." });
            }

            if (user.Role == UserRole.Admin && req.Role != UserRole.Admin)
            {
                var admins = await db.Users.CountDocumentsAsync(u => u.Role == UserRole.Admin);
                if (admins <= 1)
                {
                    return Results.BadRequest(new { message = "Нельзя снять роль с последнего администратора." });
                }
            }

            var oldRole = user.Role;
            user.Role = req.Role;
            await db.Users.ReplaceOneAsync(u => u.Id == id, user);
            await notifications.NotifyAsync(user.Id, $"Ваша роль изменена: {oldRole} → {req.Role}.", "account");

            return Results.Ok(AuthHelpers.UserView(user));
        }).RequireAuthorization(admin);

        api.MapDelete("/admin/users/{id:guid}", async (Guid id, ClaimsPrincipal user, Db db, CourseClient courses, NotificationClient notifications) =>
        {
            if (id == AuthHelpers.UserId(user))
            {
                return Results.BadRequest(new { message = "Нельзя удалить самого себя." });
            }

            var target = await db.Users.Find(u => u.Id == id).FirstOrDefaultAsync();
            if (target is null)
            {
                return Results.NotFound(new { message = "Пользователь не найден." });
            }

            if (target.Role == UserRole.Admin)
            {
                var admins = await db.Users.CountDocumentsAsync(u => u.Role == UserRole.Admin);
                if (admins <= 1)
                {
                    return Results.BadRequest(new { message = "Нельзя удалить последнего администратора." });
                }
            }

            if (await courses.CountCoursesAsync(id) > 0)
            {
                return Results.BadRequest(new { message = "У пользователя есть курсы. Сначала удалите их." });
            }

            await db.Users.DeleteOneAsync(u => u.Id == id);
            await courses.CleanupUserAsync(id);
            await notifications.DeleteForUserAsync(id);

            return Results.NoContent();
        }).RequireAuthorization(admin);

        api.MapGet("/admin/users/{id:guid}/enrollments", async (Guid id, Db db, CourseClient courses) =>
        {
            var user = await db.Users.Find(u => u.Id == id).FirstOrDefaultAsync();
            if (user is null)
            {
                return Results.NotFound(new { message = "Пользователь не найден." });
            }

            var enrollments = await courses.GetEnrollmentsAsync(id);
            return Results.Ok(enrollments.Select(e => EnrollmentView(e, user)).ToList());
        }).RequireAuthorization(admin);

        api.MapPost("/admin/users/{id:guid}/enrollments", async (
            Guid id, EnrollRequest req, Db db, CourseClient courses, NotificationClient notifications) =>
        {
            var user = await db.Users.Find(u => u.Id == id).FirstOrDefaultAsync();
            if (user is null)
            {
                return Results.NotFound(new { message = "Пользователь не найден." });
            }

            var course = await courses.GetCourseAsync(req.CourseId);
            if (course is null)
            {
                return Results.NotFound(new { message = "Курс не найден." });
            }

            var existing = (await courses.GetEnrollmentsAsync(id)).FirstOrDefault(e => e.CourseId == req.CourseId);
            if (existing is not null)
            {
                if (req.ProgressPercentage.HasValue)
                {
                    existing.ProgressPercentage = Math.Clamp(req.ProgressPercentage.Value, 0, 100);
                    existing.UpdatedAt = DateTime.UtcNow;
                    await courses.UpdateProgressAsync(id, req.CourseId, existing.ProgressPercentage);
                }

                return Results.Ok(EnrollmentView(existing, user));
            }

            var enrollment = await courses.CreateEnrollmentAsync(
                id, req.CourseId, Math.Clamp(req.ProgressPercentage ?? 0, 0, 100));

            if (enrollment is null)
            {
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

            await notifications.NotifyAsync(id, $"Вы записаны на курс «{course.Title}».", "course", link: $"/course.html?id={course.Id}");

            return Results.Ok(EnrollmentView(enrollment, user));
        }).RequireAuthorization(admin);

        api.MapPut("/admin/users/{id:guid}/enrollments/{courseId:guid}", async (
            Guid id, Guid courseId, ProgressRequest req, Db db, CourseClient courses) =>
        {
            var enrollment = (await courses.GetEnrollmentsAsync(id)).FirstOrDefault(e => e.CourseId == courseId);
            if (enrollment is null)
            {
                return Results.NotFound(new { message = "Зачисление не найдено." });
            }

            enrollment.ProgressPercentage = Math.Clamp(req.ProgressPercentage, 0, 100);
            enrollment.UpdatedAt = DateTime.UtcNow;
            var updated = await courses.UpdateProgressAsync(id, courseId, enrollment.ProgressPercentage);
            var user = await db.Users.Find(u => u.Id == id).FirstOrDefaultAsync();

            return Results.Ok(EnrollmentView(updated ?? enrollment, user));
        }).RequireAuthorization(admin);

        api.MapDelete("/admin/users/{id:guid}/enrollments/{courseId:guid}", async (Guid id, Guid courseId, CourseClient courses) =>
        {
            await courses.DeleteEnrollmentAsync(id, courseId);
            return Results.NoContent();
        }).RequireAuthorization(admin);

        api.MapGet("/admin/roles", async (Db db) =>
        {
            var roles = await db.Roles.Find(_ => true).SortBy(r => r.Name).ToListAsync();
            return Results.Ok(roles);
        }).RequireAuthorization(admin);

        api.MapGet("/admin/stats", async (Db db, CourseClient courses) =>
        {
            var courseStats = await courses.GetStatsAsync();

            return Results.Ok(new
            {
                totalUsers = await db.Users.CountDocumentsAsync(_ => true),
                students = await db.Users.CountDocumentsAsync(u => u.Role == UserRole.Student),
                teachers = await db.Users.CountDocumentsAsync(u => u.Role == UserRole.Teacher),
                admins = await db.Users.CountDocumentsAsync(u => u.Role == UserRole.Admin),
                courses = courseStats.Courses,
                publishedCourses = courseStats.PublishedCourses,
                pendingCourses = courseStats.PendingCourses,
                enrollments = courseStats.Enrollments,
                submissions = courseStats.Submissions
            });
        }).RequireAuthorization(admin);

        api.MapGet("/internal/users/{id:guid}", async (Guid id, HttpContext context, Db db, IConfiguration config) =>
        {
            if (!AuthHelpers.InternalAuthorized(context, config))
            {
                return Results.StatusCode(StatusCodes.Status401Unauthorized);
            }

            var user = await db.Users.Find(u => u.Id == id).FirstOrDefaultAsync();
            return user is null
                ? Results.NotFound(new { message = "Пользователь не найден." })
                : Results.Ok(ToInfo(user));
        });

        api.MapGet("/internal/users/by-email", async (HttpContext context, string email, Db db, IConfiguration config) =>
        {
            if (!AuthHelpers.InternalAuthorized(context, config))
            {
                return Results.StatusCode(StatusCodes.Status401Unauthorized);
            }

            var normalized = email.Trim().ToLowerInvariant();
            var user = await db.Users.Find(u => u.Email == normalized).FirstOrDefaultAsync();
            return user is null
                ? Results.NotFound(new { message = "Пользователь не найден." })
                : Results.Ok(ToInfo(user));
        });

        api.MapPost("/internal/users/batch", async (HttpContext context, UserIdsRequest req, Db db, IConfiguration config) =>
        {
            if (!AuthHelpers.InternalAuthorized(context, config))
            {
                return Results.StatusCode(StatusCodes.Status401Unauthorized);
            }

            var ids = req.Ids.Distinct().ToList();
            if (ids.Count == 0)
            {
                return Results.Ok(new List<UserInfo>());
            }

            var users = await db.Users.Find(u => ids.Contains(u.Id)).ToListAsync();
            return Results.Ok(users.Select(ToInfo).ToList());
        });

        api.MapGet("/internal/users/by-role", async (HttpContext context, UserRole role, Db db, IConfiguration config) =>
        {
            if (!AuthHelpers.InternalAuthorized(context, config))
            {
                return Results.StatusCode(StatusCodes.Status401Unauthorized);
            }

            var users = await db.Users.Find(u => u.Role == role).ToListAsync();
            return Results.Ok(users.Select(ToInfo).ToList());
        });

        api.MapGet("/internal/stats", async (HttpContext context, Db db, IConfiguration config) =>
        {
            if (!AuthHelpers.InternalAuthorized(context, config))
            {
                return Results.StatusCode(StatusCodes.Status401Unauthorized);
            }

            return Results.Ok(new
            {
                totalUsers = await db.Users.CountDocumentsAsync(_ => true),
                students = await db.Users.CountDocumentsAsync(u => u.Role == UserRole.Student),
                teachers = await db.Users.CountDocumentsAsync(u => u.Role == UserRole.Teacher),
                admins = await db.Users.CountDocumentsAsync(u => u.Role == UserRole.Admin)
            });
        });
    }

    private static UserInfo ToInfo(User user)
    {
        return new UserInfo
        {
            Id = user.Id,
            Email = user.Email,
            FullName = user.FullName,
            Role = user.Role
        };
    }

    private static object EnrollmentView(EnrollmentInfo enrollment, User? user)
    {
        return new
        {
            enrollment.Id,
            enrollment.UserId,
            StudentName = user?.FullName ?? "Неизвестный пользователь",
            Email = user?.Email ?? string.Empty,
            enrollment.CourseId,
            CourseTitle = string.IsNullOrEmpty(enrollment.CourseTitle) ? "Неизвестный курс" : enrollment.CourseTitle,
            enrollment.ProgressPercentage,
            enrollment.EnrolledAt,
            enrollment.UpdatedAt
        };
    }
}
