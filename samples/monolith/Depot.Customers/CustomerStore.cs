using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Entity;

namespace Depot.Customers
{
    [Table("Customers", Schema = "dbo")]
    public class Customer
    {
        public int Id { get; set; }
        public string Name { get; set; }
    }

    // No attribute: the table name comes from the Entity Framework convention.
    public class Address
    {
        public int Id { get; set; }
        public string City { get; set; }
    }

    public class CustomerContext : DbContext
    {
        public DbSet<Customer> Customers { get; set; }
        public DbSet<Address> Addresses { get; set; }
    }

    public class CustomerStore
    {
        readonly CustomerContext _context = new CustomerContext();

        public Customer Get(int id)
        {
            return _context.Customers.Find(id);
        }

        public void Move(Address address)
        {
            _context.Addresses.Add(address);
            _context.SaveChanges();
        }
    }
}
