using System.Data.SqlClient;

namespace Depot.Common
{
    public static class Db
    {
        public const string Schema = "dbo";
        public const string AuditTable = "AuditTrail";

        public static SqlConnection Open()
        {
            var connection = new SqlConnection("Server=db.example.test;Database=Depot;Integrated Security=true");
            connection.Open();
            return connection;
        }

        public static void Run(string sql)
        {
            using (var connection = Open())
                new SqlCommand(sql, connection).ExecuteNonQuery();
        }

        public static void Audit(string action)
        {
            var command = new SqlCommand("INSERT INTO " + Schema + "." + AuditTable + " (Action) VALUES (@action)", Open());
            command.Parameters.AddWithValue("@action", action);
            command.ExecuteNonQuery();
        }
    }
}
