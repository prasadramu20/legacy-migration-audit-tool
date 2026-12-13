using System.Data.Linq.Mapping;
using System.Data.SqlClient;
using Depot.Common;

namespace Depot.Reporting
{
    [Table(Name = "dbo.Invoices")]
    public class Invoice
    {
        [Column] public int Id { get; set; }
    }

    public class Reports
    {
        const string Sales =
            "SELECT c.Name, SUM(o.Total) FROM Orders o " +
            "LEFT OUTER JOIN Customers c ON c.Id = o.CustomerId " +
            "WHERE o.Id IN (SELECT OrderId FROM Invoices) GROUP BY c.Name";

        public void SalesByCustomer()
        {
            new SqlCommand(Sales, Db.Open()).ExecuteReader();
        }

        public void Shortages()
        {
            var filter = " WHERE OnHand < Reserved";
            new SqlCommand("SELECT * FROM Stock" + filter, Db.Open()).ExecuteReader();
        }

        public void Snapshot()
        {
            Db.Run("SELECT * INTO StockSnapshot FROM Stock; TRUNCATE TABLE ReportCache;");
        }
    }
}
