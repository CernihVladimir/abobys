using MongoDB.Bson.Serialization.Conventions;
using MongoDB.Driver;

namespace LmsPlatform.NotificationsService;

public class Db
{
    static Db()
    {
        var pack = new ConventionPack
        {
            new CamelCaseElementNameConvention(),
            new IgnoreIfNullConvention(true)
        };

        ConventionRegistry.Register("LmsNotifications", pack, _ => true);
    }

    public Db(IConfiguration config)
    {
        var client = new MongoClient(config["MongoDb:ConnectionString"] ?? "mongodb://localhost:27017");
        Database = client.GetDatabase(config["MongoDb:DatabaseName"] ?? "LmsNotifications");
    }

    public IMongoDatabase Database { get; }

    public IMongoCollection<Notification> Notifications => Database.GetCollection<Notification>("notifications");
}
