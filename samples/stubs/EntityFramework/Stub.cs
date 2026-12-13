// Just enough of Entity Framework 6 for the sample to compile without downloading it.
namespace System.Data.Entity
{
    public class DbContext
    {
        public int SaveChanges() { return 0; }
    }

    public class DbSet<T> where T : class
    {
        public T Add(T entity) { return entity; }
        public T Find(params object[] keys) { return null; }
    }
}
