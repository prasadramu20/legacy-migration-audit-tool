using System.Data;
using System.Data.SqlClient;
using Depot.Common;

namespace Depot.Inventory
{
    public class StockRepository
    {
        public void Levels()
        {
            new SqlCommand("select p.Name, s.OnHand from Products p, Stock s where s.ProductId = p.Id", Db.Open()).ExecuteReader();
        }

        public void Merge()
        {
            // Oracle syntax, as a package call would send it.
            Db.Run("MERGE INTO WAREHOUSE.STOCK s USING (SELECT * FROM WAREHOUSE.STOCK_FEED) f ON (s.PRODUCT_ID = f.PRODUCT_ID) " +
                   "WHEN MATCHED THEN UPDATE SET s.ON_HAND = f.ON_HAND");
        }

        public void Recent()
        {
            Db.Run("WITH recent AS (SELECT ProductId FROM StockMovements WHERE At > SYSDATE - 1) " +
                   "SELECT * FROM recent r JOIN Products p ON p.Id = r.ProductId");
        }

        public void Recount(int product)
        {
            Db.Run("EXEC dbo.usp_Recount @product = " + product);
        }

        public void Trim(int days)
        {
            var sql = "DELETE FROM StockMovements";
            sql += " WHERE At < DATEADD(day, -" + days + ", GETDATE())";
            Db.Run(sql);
        }

        public void Count(string table)
        {
            Db.Run("SELECT COUNT(*) FROM " + table);
        }

        public void Explain()
        {
            // Not SQL, although it reads a little like it.
            System.Console.WriteLine("Select a product from the list to update the set of counts.");
        }
    }
}
