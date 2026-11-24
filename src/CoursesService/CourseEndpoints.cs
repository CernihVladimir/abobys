using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using MongoDB.Bson;
using MongoDB.Driver;

namespace LmsPlatform.CoursesService;

public static class CourseEndpoints
{
    public static void MapCourses(RouteGroupBuilder api)
    {
        Action<AuthorizationPolicyBuilder> teacherOrAdmin = p => p.RequireRole("Teacher", "Admin");

        api.MapGet("/courses", async (CourseStatus? status, string? search, bool? mine, ClaimsPrincipal user, Db db, CourseProgressService progress) =>
        {
            var role = AuthHelpers.UserRoleOf(user);
            var userId = AuthHelpers.UserId(user);
            var filter = Builders<Course>.Filter.Empty;

            if (mine == true)
            {
                if (role == UserRole.Student)
                {
                    var ids = await db.Enrollments.Find(e => e.UserId == userId).Project(e => e.CourseId).ToListAsync();
                    filter &= Builders<Course>.Filter.In(c => c.Id, ids);
                    filter &= Builders<Course>.Filter.Eq(c => c.Status, CourseStatus.Published);
                }
                else
                {
                    filter &= Builders<Course>.Filter.Eq(c => c.TeacherId, userId);
                }
            }
            else if (role == UserRole.Student)
            {
                filter &= Builders<Course>.Filter.Eq(c => c.Status, CourseStatus.Published);
            }
            else if (role == UserRole.Teacher)
            {
                filter &= Builders<Course>.Filter.Or(
                    Builders<Course>.Filter.Eq(c => c.Status, CourseStatus.Published),
                    Builders<Course>.Filter.Eq(c => c.TeacherId, userId));
            }

            if (status.HasValue)
            {
                if (role == UserRole.Student && status.Value != CourseStatus.Published)
                {
                    return Results.StatusCode(StatusCodes.Status403Forbidden);
                }

                if (role == UserRole.Teacher && status.Value != CourseStatus.Published)
                {
                    filter &= Builders<Course>.Filter.Eq(c => c.TeacherId, userId);
                }

                filter &= Builders<Course>.Filter.Eq(c => c.Status, status.Value);
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                var regex = new BsonRegularExpression(Regex.Escape(search.Trim()), "i");
                filter &= Builders<Course>.Filter.Or(
                    Builders<Course>.Filter.Regex(c => c.Title, regex),
                    Builders<Course>.Filter.Regex(c => c.Description, regex));
            }

            var courses = await db.Courses.Find(filter).SortByDescending(c => c.CreatedAt).ToListAsync();
            return Results.Ok(await progress.CourseSummaries(courses, role == UserRole.Student ? userId : null));
        }).RequireAuthorization();

        api.MapGet("/courses/{id:guid}", async (Guid id, ClaimsPrincipal user, Db db, CourseProgressService progress) =>
        {
            var course = await db.Courses.Find(c => c.Id == id).FirstOrDefaultAsync();
            if (course is null)
            {
                return Results.NotFound(new { message = "Курс не найден." });
            }

            var role = AuthHelpers.UserRoleOf(user);
            var userId = AuthHelpers.UserId(user);

            if (role == UserRole.Student && course.Status != CourseStatus.Published)
            {
                return Results.NotFound(new { message = "Курс не найден." });
            }

            if (role == UserRole.Teacher && course.Status != CourseStatus.Published && course.TeacherId != userId)
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            return Results.Ok(await progress.CourseDetail(course, user));
        }).RequireAuthorization();

        api.MapPost("/courses", async (CourseRequest req, ClaimsPrincipal user, Db db, AuthClient auth) =>
        {
            if (string.IsNullOrWhiteSpace(req.Title))
            {
                return Results.BadRequest(new { message = "Введите название курса." });
            }

            var role = AuthHelpers.UserRoleOf(user);
            var teacherId = AuthHelpers.UserId(user);

            if (role == UserRole.Admin && req.TeacherId.HasValue)
            {
                var teacher = (await auth.GetUsersAsync(new[] { req.TeacherId.Value })).FirstOrDefault();
                if (teacher is null || teacher.Role != UserRole.Teacher)
                {
                    return Results.BadRequest(new { message = "Преподаватель не найден." });
                }

                teacherId = teacher.Id;
            }

            var course = new Course
            {
                Title = req.Title.Trim(),
                Description = req.Description?.Trim() ?? string.Empty,
                TheoryContent = req.TheoryContent ?? string.Empty,
                VideoUrls = Links(req.VideoUrls),
                PresentationUrls = Links(req.PresentationUrls),
                TeacherId = teacherId
            };

            await db.Courses.InsertOneAsync(course);
            return Results.Created($"/api/courses/{course.Id}", new { course.Id });
        }).RequireAuthorization(teacherOrAdmin);

        api.MapPut("/courses/{id:guid}", async (Guid id, CourseRequest req, ClaimsPrincipal user, Db db) =>
        {
            var course = await db.Courses.Find(c => c.Id == id).FirstOrDefaultAsync();
            if (course is null)
            {
                return Results.NotFound(new { message = "Курс не найден." });
            }

            if (!CanManage(course, user))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            if (req.Title is not null)
            {
                if (string.IsNullOrWhiteSpace(req.Title))
                {
                    return Results.BadRequest(new { message = "Название курса не может быть пустым." });
                }

                course.Title = req.Title.Trim();
            }

            if (req.Description is not null) course.Description = req.Description.Trim();
            if (req.TheoryContent is not null) course.TheoryContent = req.TheoryContent;
            if (req.VideoUrls is not null) course.VideoUrls = Links(req.VideoUrls);
            if (req.PresentationUrls is not null) course.PresentationUrls = Links(req.PresentationUrls);

            course.UpdatedAt = DateTime.UtcNow;
            await db.Courses.ReplaceOneAsync(c => c.Id == id, course);

            return Results.Ok(new { course.Id });
        }).RequireAuthorization(teacherOrAdmin);

        api.MapDelete("/courses/{id:guid}", async (Guid id, ClaimsPrincipal user, Db db) =>
        {
            var course = await db.Courses.Find(c => c.Id == id).FirstOrDefaultAsync();
            if (course is null)
            {
                return Results.NotFound(new { message = "Курс не найден." });
            }

            if (!CanManage(course, user))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            await db.Courses.DeleteOneAsync(c => c.Id == id);
            await db.Enrollments.DeleteManyAsync(e => e.CourseId == id);
            await db.Submissions.DeleteManyAsync(s => s.CourseId == id);

            return Results.NoContent();
        }).RequireAuthorization(teacherOrAdmin);

        api.MapPost("/courses/{id:guid}/submit", async (Guid id, ClaimsPrincipal user, Db db, NotificationClient notifications) =>
        {
            var course = await db.Courses.Find(c => c.Id == id).FirstOrDefaultAsync();
            if (course is null)
            {
                return Results.NotFound(new { message = "Курс не найден." });
            }

            if (!CanManage(course, user))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            if (course.Status == CourseStatus.Published)
            {
                return Results.BadRequest(new { message = "Курс уже опубликован." });
            }

            course.Status = CourseStatus.PendingReview;
            course.RejectionComment = null;
            course.UpdatedAt = DateTime.UtcNow;
            await db.Courses.ReplaceOneAsync(c => c.Id == id, course);

            await notifications.NotifyRoleAsync(UserRole.Admin, $"Курс «{course.Title}» отправлен на проверку.", "course", "/admin.html");

            return Results.Ok(new { status = course.Status });
        }).RequireAuthorization(teacherOrAdmin);

        api.MapPost("/courses/{id:guid}/approve", async (Guid id, Db db, NotificationClient notifications) =>
        {
            var course = await db.Courses.Find(c => c.Id == id).FirstOrDefaultAsync();
            if (course is null)
            {
                return Results.NotFound(new { message = "Курс не найден." });
            }

            course.Status = CourseStatus.Published;
            course.RejectionComment = null;
            course.UpdatedAt = DateTime.UtcNow;
            await db.Courses.ReplaceOneAsync(c => c.Id == id, course);

            await notifications.NotifyAsync(course.TeacherId, $"Курс «{course.Title}» опубликован.", "course", link: $"/course.html?id={course.Id}");

            return Results.Ok(new { status = course.Status });
        }).RequireAuthorization(p => p.RequireRole("Admin"));

        api.MapPost("/courses/{id:guid}/reject", async (Guid id, RejectRequest req, Db db, NotificationClient notifications) =>
        {
            var course = await db.Courses.Find(c => c.Id == id).FirstOrDefaultAsync();
            if (course is null)
            {
                return Results.NotFound(new { message = "Курс не найден." });
            }

            course.Status = CourseStatus.Rejected;
            course.RejectionComment = string.IsNullOrWhiteSpace(req.Comment) ? null : req.Comment.Trim();
            course.UpdatedAt = DateTime.UtcNow;
            await db.Courses.ReplaceOneAsync(c => c.Id == id, course);

            var comment = course.RejectionComment is null ? string.Empty : $" Причина: {course.RejectionComment}";
            await notifications.NotifyAsync(course.TeacherId, $"Курс «{course.Title}» отклонён.{comment}", "course", link: "/courses.html");

            return Results.Ok(new { status = course.Status });
        }).RequireAuthorization(p => p.RequireRole("Admin"));

        api.MapPost("/courses/{id:guid}/enroll", async (Guid id, ClaimsPrincipal user, Db db, NotificationClient notifications) =>
        {
            var course = await db.Courses.Find(c => c.Id == id).FirstOrDefaultAsync();
            if (course is null || course.Status != CourseStatus.Published)
            {
                return Results.NotFound(new { message = "Опубликованный курс не найден." });
            }

            var userId = AuthHelpers.UserId(user);
            var existing = await db.Enrollments.Find(e => e.UserId == userId && e.CourseId == id).FirstOrDefaultAsync();
            if (existing is not null)
            {
                return Results.Ok(existing);
            }

            var enrollment = new Enrollment { UserId = userId, CourseId = id };
            await db.Enrollments.InsertOneAsync(enrollment);
            await notifications.NotifyAsync(userId, $"Вы записаны на курс «{course.Title}».", "course", link: $"/course.html?id={course.Id}");

            return Results.Ok(enrollment);
        }).RequireAuthorization(p => p.RequireRole("Student"));

        api.MapDelete("/courses/{id:guid}/enroll", async (Guid id, ClaimsPrincipal user, Db db) =>
        {
            var userId = AuthHelpers.UserId(user);
            await db.Enrollments.DeleteOneAsync(e => e.UserId == userId && e.CourseId == id);
            await db.Submissions.DeleteManyAsync(s => s.StudentId == userId && s.CourseId == id);

            return Results.NoContent();
        }).RequireAuthorization(p => p.RequireRole("Student"));

        api.MapGet("/courses/{id:guid}/students", async (Guid id, ClaimsPrincipal user, Db db, AuthClient auth) =>
        {
            var course = await db.Courses.Find(c => c.Id == id).FirstOrDefaultAsync();
            if (course is null)
            {
                return Results.NotFound(new { message = "Курс не найден." });
            }

            if (!CanManage(course, user))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var enrollments = await db.Enrollments.Find(e => e.CourseId == id).ToListAsync();
            var userMap = await auth.GetUserMapAsync(enrollments.Select(e => e.UserId));

            var result = enrollments.Select(e =>
            {
                var student = userMap.GetValueOrDefault(e.UserId);
                return new
                {
                    e.UserId,
                    FullName = student?.FullName ?? "Неизвестный студент",
                    Email = student?.Email ?? string.Empty,
                    e.ProgressPercentage,
                    e.EnrolledAt
                };
            }).OrderByDescending(s => s.ProgressPercentage).ToList();

            return Results.Ok(result);
        }).RequireAuthorization(teacherOrAdmin);

        api.MapPost("/courses/{id:guid}/assignments", async (
            Guid id, AssignmentRequest req, ClaimsPrincipal user, Db db,
            NotificationClient notifications, CourseProgressService progress) =>
        {
            var course = await db.Courses.Find(c => c.Id == id).FirstOrDefaultAsync();
            if (course is null)
            {
                return Results.NotFound(new { message = "Курс не найден." });
            }

            if (!CanManage(course, user))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            if (string.IsNullOrWhiteSpace(req.Title))
            {
                return Results.BadRequest(new { message = "Введите название задания." });
            }

            var maxPoints = req.MaxPoints ?? 100;
            if (maxPoints < 1 || maxPoints > 1000)
            {
                return Results.BadRequest(new { message = "Баллы должны быть от 1 до 1000." });
            }

            var assignment = new Assignment
            {
                Title = req.Title.Trim(),
                Description = req.Description?.Trim() ?? string.Empty,
                Deadline = req.Deadline?.ToUniversalTime(),
                MaxPoints = maxPoints
            };

            course.Assignments.Add(assignment);
            course.UpdatedAt = DateTime.UtcNow;
            await db.Courses.ReplaceOneAsync(c => c.Id == id, course);

            var enrollments = await db.Enrollments.Find(e => e.CourseId == id).ToListAsync();
            await notifications.NotifyManyAsync(
                enrollments.Select(e => e.UserId),
                $"Новое задание в курсе «{course.Title}»: «{assignment.Title}».{DeadlineText(assignment)}",
                "assignment",
                assignment.Deadline,
                $"/course.html?id={id}");

            await progress.RecalcCourseAsync(id);
            return Results.Ok(assignment);
        }).RequireAuthorization(teacherOrAdmin);

        api.MapPut("/courses/{id:guid}/assignments/{assignmentId:guid}", async (
            Guid id, Guid assignmentId, AssignmentRequest req, ClaimsPrincipal user, Db db) =>
        {
            var course = await db.Courses.Find(c => c.Id == id).FirstOrDefaultAsync();
            if (course is null)
            {
                return Results.NotFound(new { message = "Курс не найден." });
            }

            if (!CanManage(course, user))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var assignment = course.Assignments.FirstOrDefault(a => a.Id == assignmentId);
            if (assignment is null)
            {
                return Results.NotFound(new { message = "Задание не найдено." });
            }

            if (req.Title is not null)
            {
                if (string.IsNullOrWhiteSpace(req.Title))
                {
                    return Results.BadRequest(new { message = "Название задания не может быть пустым." });
                }

                assignment.Title = req.Title.Trim();
            }

            if (req.Description is not null) assignment.Description = req.Description.Trim();
            if (req.Deadline.HasValue) assignment.Deadline = req.Deadline.Value.ToUniversalTime();

            if (req.MaxPoints.HasValue)
            {
                if (req.MaxPoints < 1 || req.MaxPoints > 1000)
                {
                    return Results.BadRequest(new { message = "Баллы должны быть от 1 до 1000." });
                }

                assignment.MaxPoints = req.MaxPoints.Value;
            }

            course.UpdatedAt = DateTime.UtcNow;
            await db.Courses.ReplaceOneAsync(c => c.Id == id, course);

            return Results.Ok(assignment);
        }).RequireAuthorization(teacherOrAdmin);

        api.MapDelete("/courses/{id:guid}/assignments/{assignmentId:guid}", async (
            Guid id, Guid assignmentId, ClaimsPrincipal user, Db db, CourseProgressService progress) =>
        {
            var course = await db.Courses.Find(c => c.Id == id).FirstOrDefaultAsync();
            if (course is null)
            {
                return Results.NotFound(new { message = "Курс не найден." });
            }

            if (!CanManage(course, user))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var assignment = course.Assignments.FirstOrDefault(a => a.Id == assignmentId);
            if (assignment is null)
            {
                return Results.NotFound(new { message = "Задание не найдено." });
            }

            course.Assignments.Remove(assignment);
            course.UpdatedAt = DateTime.UtcNow;
            await db.Courses.ReplaceOneAsync(c => c.Id == id, course);
            await db.Submissions.DeleteManyAsync(s => s.AssignmentId == assignmentId);
            await progress.RecalcCourseAsync(id);

            return Results.NoContent();
        }).RequireAuthorization(teacherOrAdmin);

        api.MapPost("/courses/{id:guid}/assignments/{assignmentId:guid}/submit", async (
            Guid id, Guid assignmentId, SubmitRequest req, ClaimsPrincipal user, Db db,
            AuthClient auth, NotificationClient notifications, CourseProgressService progress) =>
        {
            var course = await db.Courses.Find(c => c.Id == id).FirstOrDefaultAsync();
            if (course is null || course.Status != CourseStatus.Published)
            {
                return Results.NotFound(new { message = "Опубликованный курс не найден." });
            }

            var assignment = course.Assignments.FirstOrDefault(a => a.Id == assignmentId);
            if (assignment is null)
            {
                return Results.NotFound(new { message = "Задание не найдено." });
            }

            var studentId = AuthHelpers.UserId(user);
            var enrollment = await db.Enrollments.Find(e => e.UserId == studentId && e.CourseId == id).FirstOrDefaultAsync();
            if (enrollment is null)
            {
                return Results.BadRequest(new { message = "Сначала запишитесь на курс." });
            }

            if (string.IsNullOrWhiteSpace(req.Content))
            {
                return Results.BadRequest(new { message = "Решение не может быть пустым." });
            }

            var submission = await db.Submissions
                .Find(s => s.AssignmentId == assignmentId && s.StudentId == studentId)
                .FirstOrDefaultAsync();

            if (submission is null)
            {
                submission = new Submission
                {
                    AssignmentId = assignmentId,
                    CourseId = id,
                    StudentId = studentId,
                    Content = req.Content.Trim()
                };

                await db.Submissions.InsertOneAsync(submission);
            }
            else
            {
                submission.Content = req.Content.Trim();
                submission.Status = AssignmentStatus.NotSolved;
                submission.Comment = null;
                submission.SubmittedAt = DateTime.UtcNow;
                submission.CheckedAt = null;
                submission.CheckedBy = null;

                await db.Submissions.ReplaceOneAsync(s => s.Id == submission.Id, submission);
            }

            var student = (await auth.GetUsersAsync(new[] { studentId })).FirstOrDefault();
            await notifications.NotifyAsync(course.TeacherId,
                $"Студент {student?.FullName ?? "студент"} отправил решение «{assignment.Title}».",
                "assignment", link: "/courses.html");

            await progress.RecalcProgressAsync(studentId, id);
            return Results.Ok(CourseProgressService.SubmissionView(submission, student?.FullName ?? string.Empty));
        }).RequireAuthorization(p => p.RequireRole("Student"));

        api.MapGet("/courses/{id:guid}/assignments/{assignmentId:guid}/submissions", async (
            Guid id, Guid assignmentId, ClaimsPrincipal user, Db db, AuthClient auth) =>
        {
            var course = await db.Courses.Find(c => c.Id == id).FirstOrDefaultAsync();
            if (course is null)
            {
                return Results.NotFound(new { message = "Курс не найден." });
            }

            if (!CanManage(course, user))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            if (course.Assignments.All(a => a.Id != assignmentId))
            {
                return Results.NotFound(new { message = "Задание не найдено." });
            }

            var submissions = await db.Submissions
                .Find(s => s.AssignmentId == assignmentId)
                .SortByDescending(s => s.SubmittedAt)
                .ToListAsync();

            var studentMap = await auth.GetUserMapAsync(submissions.Select(s => s.StudentId));

            return Results.Ok(submissions.Select(s =>
                CourseProgressService.SubmissionView(s, studentMap.GetValueOrDefault(s.StudentId)?.FullName ?? "Неизвестный студент")).ToList());
        }).RequireAuthorization(teacherOrAdmin);

        api.MapPut("/courses/{id:guid}/assignments/{assignmentId:guid}/submissions/{submissionId:guid}", async (
            Guid id, Guid assignmentId, Guid submissionId, ReviewRequest req, ClaimsPrincipal user, Db db,
            AuthClient auth, NotificationClient notifications, CourseProgressService progress) =>
        {
            var course = await db.Courses.Find(c => c.Id == id).FirstOrDefaultAsync();
            if (course is null)
            {
                return Results.NotFound(new { message = "Курс не найден." });
            }

            if (!CanManage(course, user))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var assignment = course.Assignments.FirstOrDefault(a => a.Id == assignmentId);
            if (assignment is null)
            {
                return Results.NotFound(new { message = "Задание не найдено." });
            }

            var submission = await db.Submissions
                .Find(s => s.Id == submissionId && s.AssignmentId == assignmentId)
                .FirstOrDefaultAsync();

            if (submission is null)
            {
                return Results.NotFound(new { message = "Решение не найдено." });
            }

            submission.Status = req.Status;
            submission.Comment = string.IsNullOrWhiteSpace(req.Comment) ? null : req.Comment.Trim();
            submission.CheckedAt = DateTime.UtcNow;
            submission.CheckedBy = AuthHelpers.UserId(user);

            await db.Submissions.ReplaceOneAsync(s => s.Id == submission.Id, submission);
            await progress.RecalcProgressAsync(submission.StudentId, id);

            var statusText = req.Status == AssignmentStatus.Solved ? "решено" : "не решено";
            await notifications.NotifyAsync(submission.StudentId,
                $"Задание «{assignment.Title}» проверено: {statusText}.",
                "assignment", link: $"/course.html?id={id}");

            var student = (await auth.GetUsersAsync(new[] { submission.StudentId })).FirstOrDefault();
            return Results.Ok(CourseProgressService.SubmissionView(submission, student?.FullName ?? string.Empty));
        }).RequireAuthorization(teacherOrAdmin);

        api.MapGet("/internal/courses/{id:guid}", async (
            Guid id, HttpContext context, Db db, IConfiguration config) =>
        {
            if (!AuthHelpers.InternalAuthorized(context, config))
            {
                return Results.StatusCode(StatusCodes.Status401Unauthorized);
            }

            var course = await db.Courses.Find(c => c.Id == id).FirstOrDefaultAsync();
            return course is null
                ? Results.NotFound(new { message = "Курс не найден." })
                : Results.Ok(new { course.Id, course.Title, course.TeacherId, course.Status });
        });

        api.MapGet("/internal/users/{id:guid}/courses/count", async (
            Guid id, HttpContext context, Db db, IConfiguration config) =>
        {
            if (!AuthHelpers.InternalAuthorized(context, config))
            {
                return Results.StatusCode(StatusCodes.Status401Unauthorized);
            }

            var count = await db.Courses.CountDocumentsAsync(c => c.TeacherId == id);
            return Results.Ok(new { count });
        });

        api.MapDelete("/internal/users/{id:guid}/cleanup", async (
            Guid id, HttpContext context, Db db, IConfiguration config) =>
        {
            if (!AuthHelpers.InternalAuthorized(context, config))
            {
                return Results.StatusCode(StatusCodes.Status401Unauthorized);
            }

            await db.Enrollments.DeleteManyAsync(e => e.UserId == id);
            await db.Submissions.DeleteManyAsync(s => s.StudentId == id);
            return Results.NoContent();
        });

        api.MapGet("/internal/users/{id:guid}/enrollments", async (
            Guid id, HttpContext context, Db db, IConfiguration config) =>
        {
            if (!AuthHelpers.InternalAuthorized(context, config))
            {
                return Results.StatusCode(StatusCodes.Status401Unauthorized);
            }

            var enrollments = await db.Enrollments.Find(e => e.UserId == id).ToListAsync();
            var courseIds = enrollments.Select(e => e.CourseId).Distinct().ToList();
            var courses = await db.Courses.Find(c => courseIds.Contains(c.Id)).ToListAsync();
            var titles = courses.ToDictionary(c => c.Id, c => c.Title);

            return Results.Ok(enrollments.Select(e => ToInfo(e, titles.GetValueOrDefault(e.CourseId) ?? string.Empty)).ToList());
        });

        api.MapPost("/internal/users/{id:guid}/enrollments", async (
            Guid id, InternalEnrollRequest req, HttpContext context, Db db, IConfiguration config) =>
        {
            if (!AuthHelpers.InternalAuthorized(context, config))
            {
                return Results.StatusCode(StatusCodes.Status401Unauthorized);
            }

            var course = await db.Courses.Find(c => c.Id == req.CourseId).FirstOrDefaultAsync();
            if (course is null)
            {
                return Results.NotFound(new { message = "Курс не найден." });
            }

            var enrollment = await db.Enrollments.Find(e => e.UserId == id && e.CourseId == req.CourseId).FirstOrDefaultAsync();
            if (enrollment is not null)
            {
                if (req.ProgressPercentage.HasValue)
                {
                    enrollment.ProgressPercentage = Math.Clamp(req.ProgressPercentage.Value, 0, 100);
                    enrollment.UpdatedAt = DateTime.UtcNow;
                    await db.Enrollments.ReplaceOneAsync(e => e.Id == enrollment.Id, enrollment);
                }

                return Results.Ok(ToInfo(enrollment, course.Title));
            }

            enrollment = new Enrollment
            {
                UserId = id,
                CourseId = req.CourseId,
                ProgressPercentage = Math.Clamp(req.ProgressPercentage ?? 0, 0, 100)
            };

            await db.Enrollments.InsertOneAsync(enrollment);
            return Results.Ok(ToInfo(enrollment, course.Title));
        });

        api.MapPut("/internal/users/{id:guid}/enrollments/{courseId:guid}", async (
            Guid id, Guid courseId, InternalProgressRequest req, HttpContext context, Db db, IConfiguration config) =>
        {
            if (!AuthHelpers.InternalAuthorized(context, config))
            {
                return Results.StatusCode(StatusCodes.Status401Unauthorized);
            }

            var enrollment = await db.Enrollments.Find(e => e.UserId == id && e.CourseId == courseId).FirstOrDefaultAsync();
            if (enrollment is null)
            {
                return Results.NotFound(new { message = "Зачисление не найдено." });
            }

            enrollment.ProgressPercentage = Math.Clamp(req.ProgressPercentage, 0, 100);
            enrollment.UpdatedAt = DateTime.UtcNow;
            await db.Enrollments.ReplaceOneAsync(e => e.Id == enrollment.Id, enrollment);

            var course = await db.Courses.Find(c => c.Id == courseId).FirstOrDefaultAsync();
            return Results.Ok(ToInfo(enrollment, course?.Title ?? string.Empty));
        });

        api.MapDelete("/internal/users/{id:guid}/enrollments/{courseId:guid}", async (
            Guid id, Guid courseId, HttpContext context, Db db, IConfiguration config) =>
        {
            if (!AuthHelpers.InternalAuthorized(context, config))
            {
                return Results.StatusCode(StatusCodes.Status401Unauthorized);
            }

            await db.Enrollments.DeleteOneAsync(e => e.UserId == id && e.CourseId == courseId);
            await db.Submissions.DeleteManyAsync(s => s.StudentId == id && s.CourseId == courseId);
            return Results.NoContent();
        });

        api.MapGet("/internal/stats", async (HttpContext context, Db db, IConfiguration config) =>
        {
            if (!AuthHelpers.InternalAuthorized(context, config))
            {
                return Results.StatusCode(StatusCodes.Status401Unauthorized);
            }

            return Results.Ok(new
            {
                courses = await db.Courses.CountDocumentsAsync(_ => true),
                publishedCourses = await db.Courses.CountDocumentsAsync(c => c.Status == CourseStatus.Published),
                pendingCourses = await db.Courses.CountDocumentsAsync(c => c.Status == CourseStatus.PendingReview),
                enrollments = await db.Enrollments.CountDocumentsAsync(_ => true),
                submissions = await db.Submissions.CountDocumentsAsync(_ => true)
            });
        });
    }

    private static bool CanManage(Course course, ClaimsPrincipal user)
    {
        return AuthHelpers.UserRoleOf(user) == UserRole.Admin || course.TeacherId == AuthHelpers.UserId(user);
    }

    private static List<string> Links(IEnumerable<string>? values)
    {
        return values?
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v.Trim())
            .Distinct()
            .ToList() ?? new List<string>();
    }

    private static string DeadlineText(Assignment assignment)
    {
        return assignment.Deadline.HasValue
            ? $" Дедлайн: {assignment.Deadline.Value:dd.MM.yyyy HH:mm} UTC."
            : string.Empty;
    }

    private static EnrollmentInfo ToInfo(Enrollment enrollment, string courseTitle)
    {
        return new EnrollmentInfo
        {
            Id = enrollment.Id,
            UserId = enrollment.UserId,
            CourseId = enrollment.CourseId,
            CourseTitle = courseTitle,
            ProgressPercentage = enrollment.ProgressPercentage,
            EnrolledAt = enrollment.EnrolledAt,
            UpdatedAt = enrollment.UpdatedAt
        };
    }
}
