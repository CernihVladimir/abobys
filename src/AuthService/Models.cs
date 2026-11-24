using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace LmsPlatform.AuthService;

public enum UserRole
{
    Admin,
    Teacher,
    Student
}

public enum CourseStatus
{
    Draft,
    PendingReview,
    Published,
    Rejected
}

public class User
{
    [BsonId]
    [BsonRepresentation(BsonType.String)]
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Email { get; set; } = string.Empty;

    public string PasswordHash { get; set; } = string.Empty;

    public string FullName { get; set; } = string.Empty;

    [BsonRepresentation(BsonType.String)]
    public UserRole Role { get; set; } = UserRole.Student;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class Role
{
    [BsonId]
    [BsonRepresentation(BsonType.String)]
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public List<string> Permissions { get; set; } = new();

    public bool IsSystem { get; set; } = true;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class RegisterRequest
{
    public string? FullName { get; set; }

    public string? Email { get; set; }

    public string? Password { get; set; }

    public UserRole Role { get; set; } = UserRole.Student;
}

public class LoginRequest
{
    public string? Email { get; set; }

    public string? Password { get; set; }
}

public class CreateUserRequest
{
    public string? FullName { get; set; }

    public string? Email { get; set; }

    public string? Password { get; set; }

    public UserRole Role { get; set; } = UserRole.Student;
}

public class UpdateUserRequest
{
    public string? FullName { get; set; }

    public string? Email { get; set; }

    public string? Password { get; set; }
}

public class RoleRequest
{
    public UserRole Role { get; set; } = UserRole.Student;
}

public class UserIdsRequest
{
    public List<Guid> Ids { get; set; } = new();
}

public class UserInfo
{
    public Guid Id { get; set; }

    public string Email { get; set; } = string.Empty;

    public string FullName { get; set; } = string.Empty;

    public UserRole Role { get; set; }
}

public class CourseInfo
{
    public Guid Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public Guid TeacherId { get; set; }

    public CourseStatus Status { get; set; }
}

public class EnrollmentInfo
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public Guid CourseId { get; set; }

    public string CourseTitle { get; set; } = string.Empty;

    public double ProgressPercentage { get; set; }

    public DateTime EnrolledAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}

public class EnrollRequest
{
    public Guid CourseId { get; set; }

    public double? ProgressPercentage { get; set; }
}

public class ProgressRequest
{
    public double ProgressPercentage { get; set; }
}

public class EnrollRequestInternal
{
    public Guid CourseId { get; set; }

    public double? ProgressPercentage { get; set; }
}

public class CourseStatsInternal
{
    public long Courses { get; set; }

    public long PublishedCourses { get; set; }

    public long PendingCourses { get; set; }

    public long Enrollments { get; set; }

    public long Submissions { get; set; }
}
