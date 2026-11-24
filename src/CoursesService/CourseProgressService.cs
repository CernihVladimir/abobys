using System.Security.Claims;
using MongoDB.Driver;

namespace LmsPlatform.CoursesService;

public class CourseProgressService
{
    private readonly Db _db;
    private readonly AuthClient _auth;

    public CourseProgressService(Db db, AuthClient auth)
    {
        _db = db;
        _auth = auth;
    }

    public async Task<double> RecalcProgressAsync(Guid studentId, Guid courseId)
    {
        var course = await _db.Courses.Find(c => c.Id == courseId).FirstOrDefaultAsync();
        var enrollment = await _db.Enrollments.Find(e => e.UserId == studentId && e.CourseId == courseId).FirstOrDefaultAsync();

        if (course is null || enrollment is null)
        {
            return 0;
        }

        var assignmentIds = course.Assignments.Select(a => a.Id).ToList();
        var solved = assignmentIds.Count == 0
            ? 0
            : (int)await _db.Submissions.CountDocumentsAsync(s =>
                s.StudentId == studentId &&
                s.CourseId == courseId &&
                s.Status == AssignmentStatus.Solved &&
                assignmentIds.Contains(s.AssignmentId));

        var percentage = assignmentIds.Count == 0
            ? 0
            : Math.Round((double)solved / assignmentIds.Count * 100, 2);

        await _db.Enrollments.UpdateOneAsync(
            e => e.Id == enrollment.Id,
            Builders<Enrollment>.Update
                .Set(e => e.ProgressPercentage, percentage)
                .Set(e => e.UpdatedAt, DateTime.UtcNow));

        return percentage;
    }

    public async Task RecalcCourseAsync(Guid courseId)
    {
        var enrollments = await _db.Enrollments.Find(e => e.CourseId == courseId).ToListAsync();
        foreach (var enrollment in enrollments)
        {
            await RecalcProgressAsync(enrollment.UserId, courseId);
        }
    }

    public static object SubmissionView(Submission submission, string studentName)
    {
        return new
        {
            submission.Id,
            submission.AssignmentId,
            submission.CourseId,
            submission.StudentId,
            StudentName = studentName,
            submission.Content,
            submission.Status,
            submission.Comment,
            submission.SubmittedAt,
            submission.CheckedAt
        };
    }

    public async Task<List<object>> CourseSummaries(List<Course> courses, Guid? studentId)
    {
        if (courses.Count == 0)
        {
            return new List<object>();
        }

        var teacherIds = courses.Select(c => c.TeacherId).Distinct().ToList();
        var teachers = await _auth.GetUsersAsync(teacherIds);
        var teacherMap = teachers.ToDictionary(u => u.Id, u => u.FullName);

        var courseIds = courses.Select(c => c.Id).ToList();
        var enrollments = await _db.Enrollments.Find(e => courseIds.Contains(e.CourseId)).ToListAsync();
        var counts = enrollments.GroupBy(e => e.CourseId).ToDictionary(g => g.Key, g => g.Count());
        var progress = studentId.HasValue
            ? enrollments.Where(e => e.UserId == studentId).ToDictionary(e => e.CourseId, e => e.ProgressPercentage)
            : new Dictionary<Guid, double>();

        double? Progress(Guid courseId)
        {
            return studentId.HasValue && progress.TryGetValue(courseId, out var value) ? value : null;
        }

        return courses.Select(c => (object)new
        {
            c.Id,
            c.Title,
            c.Description,
            c.TeacherId,
            TeacherName = teacherMap.GetValueOrDefault(c.TeacherId, "Неизвестный преподаватель"),
            c.Status,
            AssignmentsCount = c.Assignments.Count,
            EnrolledCount = counts.GetValueOrDefault(c.Id),
            ProgressPercentage = Progress(c.Id),
            c.CreatedAt,
            c.UpdatedAt
        }).ToList();
    }

    public async Task<object> CourseDetail(Course course, ClaimsPrincipal user)
    {
        var role = AuthHelpers.UserRoleOf(user);
        var userId = AuthHelpers.UserId(user);

        var teacher = (await _auth.GetUsersAsync(new[] { course.TeacherId })).FirstOrDefault();
        var enrolled = (int)await _db.Enrollments.CountDocumentsAsync(e => e.CourseId == course.Id);

        var submissions = new List<Submission>();
        double? myProgress = null;
        var studentName = string.Empty;

        if (role == UserRole.Student)
        {
            var enrollment = await _db.Enrollments.Find(e => e.UserId == userId && e.CourseId == course.Id).FirstOrDefaultAsync();
            myProgress = enrollment?.ProgressPercentage;

            submissions = await _db.Submissions.Find(s => s.StudentId == userId && s.CourseId == course.Id).ToListAsync();
            var student = (await _auth.GetUsersAsync(new[] { userId })).FirstOrDefault();
            studentName = student?.FullName ?? string.Empty;
        }

        var submissionMap = submissions.ToDictionary(s => s.AssignmentId);

        return new
        {
            course.Id,
            course.Title,
            course.Description,
            course.TheoryContent,
            course.VideoUrls,
            course.PresentationUrls,
            course.TeacherId,
            TeacherName = teacher?.FullName ?? "Неизвестный преподаватель",
            course.Status,
            course.RejectionComment,
            AssignmentsCount = course.Assignments.Count,
            EnrolledCount = enrolled,
            Assignments = course.Assignments.Select(a => new
            {
                a.Id,
                a.Title,
                a.Description,
                a.Deadline,
                a.MaxPoints,
                a.CreatedAt,
                MySubmission = submissionMap.TryGetValue(a.Id, out var submission)
                    ? SubmissionView(submission, studentName)
                    : null
            }).ToList(),
            MySubmissions = submissions.Select(s => SubmissionView(s, studentName)).ToList(),
            MyProgress = myProgress,
            course.CreatedAt,
            course.UpdatedAt
        };
    }
}
