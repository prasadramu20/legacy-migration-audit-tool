using System;
using System.Data.SqlClient;
using System.Runtime.Remoting;
using System.Runtime.Remoting.Channels;
using System.Runtime.Remoting.Channels.Tcp;
using System.Threading;

namespace Shop.Core
{
    public class PriceService : MarshalByRefObject
    {
        public decimal GetPrice(string sku, string connectionString)
        {
            using (SqlConnection connection = new SqlConnection(connectionString))
            {
                SqlCommand command = new SqlCommand("SELECT Price FROM Product WHERE Sku = '" + sku + "'", connection);
                connection.Open();
                return (decimal)command.ExecuteScalar();
            }
        }

        public static void Host()
        {
            ChannelServices.RegisterChannel(new TcpChannel(8085), false);
            RemotingConfiguration.RegisterWellKnownServiceType(
                typeof(PriceService), "price", WellKnownObjectMode.Singleton);
        }

        public void RunIsolated(string assemblyPath)
        {
            AppDomain domain = AppDomain.CreateDomain("plugins");
            domain.ExecuteAssembly(assemblyPath);
            AppDomain.Unload(domain);
        }

        public void Stop(Thread worker)
        {
            worker.Abort();
        }
    }
}
