using System.Data;
using System.Data.SqlClient;
using System.Text;
using Depot.Common;

namespace Depot.Orders
{
    public class OrderRepository
    {
        const string Columns = "Id, CustomerId, Total";
        static readonly string ArchiveTable = "OrderArchive";

        public void Load(int id)
        {
            new SqlCommand("SELECT " + Columns + " FROM Orders WHERE Id = " + id, Db.Open()).ExecuteReader();
        }

        public void LoadWithCustomer()
        {
            new SqlCommand(@"
                SELECT o.Id, c.Name
                FROM [dbo].[Orders] AS o
                INNER JOIN [dbo].[Customers] c ON c.Id = o.CustomerId", Db.Open()).ExecuteReader();
        }

        public void Add(int customer, decimal total)
        {
            Db.Run(string.Format("INSERT INTO Orders (CustomerId, Total) VALUES ({0}, {1})", customer, total));
        }

        public void Reserve(int product, int quantity)
        {
            Db.Run($"UPDATE Stock SET Reserved = Reserved + {quantity} WHERE ProductId = {product}");
            Db.Audit("reserve");
        }

        public void Cancel(int id)
        {
            var command = new SqlCommand("usp_CancelOrder", Db.Open()) { CommandType = CommandType.StoredProcedure };
            command.Parameters.AddWithValue("@id", id);
            command.ExecuteNonQuery();
        }

        public void Archive(int year)
        {
            Db.Run("INSERT INTO " + ArchiveTable + " SELECT * FROM Orders WHERE Year = " + year);
        }

        public void Search(string customer, bool open)
        {
            var sql = new StringBuilder("SELECT " + Columns);
            sql.Append(" FROM Orders");
            if (customer != null) sql.Append(" WHERE CustomerId = @customer");
            if (open) sql.Append(" AND Closed = 0");
            new SqlCommand(sql.ToString(), Db.Open()).ExecuteReader();
        }

        public void Purge(string suffix)
        {
            Db.Run("DELETE FROM Orders_" + suffix);
        }
    }
}
