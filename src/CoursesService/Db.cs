using MongoDB.Bson.Serialization.Conventions;
using MongoDB.Driver;

namespace LmsPlatform.CoursesService;

public class Db
{
    static Db()
    {
        var pack = new ConventionPack
        {
            new CamelCaseElementNameConvention(),
            new IgnoreIfNullConvention(true)
        };

        ConventionRegistry.Register("LmsCourses", pack, _ => true);
    }

    public Db(IConfiguration config)
    {
        var client = new MongoClient(config["MongoDb:ConnectionString"] ?? "mongodb://localhost:27017");
        Database = client.GetDatabase(config["MongoDb:DatabaseName"] ?? "LmsCourses");
    }

    public IMongoDatabase Database { get; }

    public IMongoCollection<Course> Courses => Database.GetCollection<Course>("courses");

    public IMongoCollection<Enrollment> Enrollments => Database.GetCollection<Enrollment>("enrollments");

    public IMongoCollection<Submission> Submissions => Database.GetCollection<Submission>("submissions");

    public async Task InitAsync()
    {
        await Enrollments.Indexes.CreateOneAsync(new CreateIndexModel<Enrollment>(
            Builders<Enrollment>.IndexKeys.Ascending(e => e.UserId).Ascending(e => e.CourseId),
            new CreateIndexOptions { Unique = true, Name = "ux_enrollments_user_course" }));

        await Submissions.Indexes.CreateOneAsync(new CreateIndexModel<Submission>(
            Builders<Submission>.IndexKeys.Ascending(s => s.AssignmentId).Ascending(s => s.StudentId),
            new CreateIndexOptions { Unique = true, Name = "ux_submissions_assignment_student" }));
    }
}
