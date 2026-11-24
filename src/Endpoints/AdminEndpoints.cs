using System.Security.Claims;
using System.Text.RegularExpressions;
using LmsPlatform.Data;
using LmsPlatform.Services;
using Microsoft.AspNetCore.Authorization;
using MongoDB.Bson;
using MongoDB.Driver;

namespace LmsPlatform.Endpoints;

public static class AdminEndpoints
{
    public static void MapAdmin(RouteGroupBuilder api)
    {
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
            return Results.Ok(users.Select(JwtTokenService.UserView).ToList());
        }).RequireAuthorization(p => p.RequireRole("Admin"));

        api.MapPost("/admin/users", async (CreateUserRequest req, Db db, NotificationService notifications) =>
        {
            var error = JwtTokenService.ValidateUser(req.FullName, req.Email, req.Password);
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

            return Results.Created($"/api/admin/users/{user.Id}", JwtTokenService.UserView(user));
        }).RequireAuthorization(p => p.RequireRole("Admin"));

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
            return Results.Ok(JwtTokenService.UserView(user));
        }).RequireAuthorization(p => p.RequireRole("Admin"));

        api.MapPut("/admin/users/{id:guid}/role", async (Guid id, RoleRequest req, Db db, NotificationService notifications) =>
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

            return Results.Ok(JwtTokenService.UserView(user));
        }).RequireAuthorization(p => p.RequireRole("Admin"));

        api.MapDelete("/admin/users/{id:guid}", async (Guid id, ClaimsPrincipal user, Db db) =>
        {
            if (id == JwtTokenService.UserId(user))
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

            if (await db.Courses.Find(c => c.TeacherId == id).AnyAsync())
            {
                return Results.BadRequest(new { message = "У пользователя есть курсы. Сначала удалите их." });
            }

            await db.Users.DeleteOneAsync(u => u.Id == id);
            await db.Enrollments.DeleteManyAsync(e => e.UserId == id);
            await db.Submissions.DeleteManyAsync(s => s.StudentId == id);
            await db.Notifications.DeleteManyAsync(n => n.UserId == id);

            return Results.NoContent();
        }).RequireAuthorization(p => p.RequireRole("Admin"));

        api.MapGet("/admin/users/{id:guid}/enrollments", async (Guid id, Db db) =>
        {
            var user = await db.Users.Find(u => u.Id == id).FirstOrDefaultAsync();
            if (user is null)
            {
                return Results.NotFound(new { message = "Пользователь не найден." });
            }

            var enrollments = await db.Enrollments.Find(e => e.UserId == id).ToListAsync();
            var courseIds = enrollments.Select(e => e.CourseId).ToList();
            var courses = await db.Courses.Find(c => courseIds.Contains(c.Id)).ToListAsync();
            var courseMap = courses.ToDictionary(c => c.Id);

            return Results.Ok(enrollments.Select(e =>
                EnrollmentView(e, user, courseMap.GetValueOrDefault(e.CourseId))).ToList());
        }).RequireAuthorization(p => p.RequireRole("Admin"));

        api.MapPost("/admin/users/{id:guid}/enrollments", async (Guid id, EnrollRequest req, Db db, NotificationService notifications) =>
        {
            var user = await db.Users.Find(u => u.Id == id).FirstOrDefaultAsync();
            if (user is null)
            {
                return Results.NotFound(new { message = "Пользователь не найден." });
            }

            var course = await db.Courses.Find(c => c.Id == req.CourseId).FirstOrDefaultAsync();
            if (course is null)
            {
                return Results.NotFound(new { message = "Курс не найден." });
            }

            var existing = await db.Enrollments.Find(e => e.UserId == id && e.CourseId == req.CourseId).FirstOrDefaultAsync();
            if (existing is not null)
            {
                if (req.ProgressPercentage.HasValue)
                {
                    existing.ProgressPercentage = Math.Clamp(req.ProgressPercentage.Value, 0, 100);
                    existing.UpdatedAt = DateTime.UtcNow;
                    await db.Enrollments.ReplaceOneAsync(e => e.Id == existing.Id, existing);
                }

                return Results.Ok(EnrollmentView(existing, user, course));
            }

            var enrollment = new Enrollment
            {
                UserId = id,
                CourseId = req.CourseId,
                ProgressPercentage = Math.Clamp(req.ProgressPercentage ?? 0, 0, 100)
            };

            await db.Enrollments.InsertOneAsync(enrollment);
            await notifications.NotifyAsync(id, $"Вы записаны на курс «{course.Title}».", "course", link: $"/course.html?id={course.Id}");

            return Results.Ok(EnrollmentView(enrollment, user, course));
        }).RequireAuthorization(p => p.RequireRole("Admin"));

        api.MapPut("/admin/users/{id:guid}/enrollments/{courseId:guid}", async (
            Guid id, Guid courseId, ProgressRequest req, Db db) =>
        {
            var enrollment = await db.Enrollments.Find(e => e.UserId == id && e.CourseId == courseId).FirstOrDefaultAsync();
            if (enrollment is null)
            {
                return Results.NotFound(new { message = "Зачисление не найдено." });
            }

            enrollment.ProgressPercentage = Math.Clamp(req.ProgressPercentage, 0, 100);
            enrollment.UpdatedAt = DateTime.UtcNow;
            await db.Enrollments.ReplaceOneAsync(e => e.Id == enrollment.Id, enrollment);

            var user = await db.Users.Find(u => u.Id == id).FirstOrDefaultAsync();
            var course = await db.Courses.Find(c => c.Id == courseId).FirstOrDefaultAsync();

            return Results.Ok(EnrollmentView(enrollment, user, course));
        }).RequireAuthorization(p => p.RequireRole("Admin"));

        api.MapDelete("/admin/users/{id:guid}/enrollments/{courseId:guid}", async (Guid id, Guid courseId, Db db) =>
        {
            await db.Enrollments.DeleteOneAsync(e => e.UserId == id && e.CourseId == courseId);
            await db.Submissions.DeleteManyAsync(s => s.StudentId == id && s.CourseId == courseId);

            return Results.NoContent();
        }).RequireAuthorization(p => p.RequireRole("Admin"));

        api.MapGet("/admin/roles", async (Db db) =>
        {
            var roles = await db.Roles.Find(_ => true).SortBy(r => r.Name).ToListAsync();
            return Results.Ok(roles);
        }).RequireAuthorization(p => p.RequireRole("Admin"));

        api.MapGet("/admin/stats", async (Db db) =>
        {
            return Results.Ok(new
            {
                totalUsers = await db.Users.CountDocumentsAsync(_ => true),
                students = await db.Users.CountDocumentsAsync(u => u.Role == UserRole.Student),
                teachers = await db.Users.CountDocumentsAsync(u => u.Role == UserRole.Teacher),
                admins = await db.Users.CountDocumentsAsync(u => u.Role == UserRole.Admin),
                courses = await db.Courses.CountDocumentsAsync(_ => true),
                publishedCourses = await db.Courses.CountDocumentsAsync(c => c.Status == CourseStatus.Published),
                pendingCourses = await db.Courses.CountDocumentsAsync(c => c.Status == CourseStatus.PendingReview),
                enrollments = await db.Enrollments.CountDocumentsAsync(_ => true),
                submissions = await db.Submissions.CountDocumentsAsync(_ => true)
            });
        }).RequireAuthorization(p => p.RequireRole("Admin"));
    }

    private static object EnrollmentView(Enrollment enrollment, User? user, Course? course)
    {
        return new
        {
            enrollment.Id,
            enrollment.UserId,
            StudentName = user?.FullName ?? "Неизвестный пользователь",
            Email = user?.Email ?? string.Empty,
            enrollment.CourseId,
            CourseTitle = course?.Title ?? "Неизвестный курс",
            enrollment.ProgressPercentage,
            enrollment.EnrolledAt,
            enrollment.UpdatedAt
        };
    }
}
