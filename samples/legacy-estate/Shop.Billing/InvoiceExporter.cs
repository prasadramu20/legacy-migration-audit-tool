using System.IO;
using System.Runtime.Serialization.Formatters.Binary;
using System.Web;
using Shop.Core;
using Vendor.Payments;

namespace Shop.Billing
{
    public class InvoiceExporter : PaymentGatewayBase
    {
        private readonly PaymentClient _client = new PaymentClient();

        public void Export(Cart cart)
        {
            string folder = HttpContext.Current.Server.MapPath("~/invoices");
            using (FileStream stream = File.Create(Path.Combine(folder, "latest.bin")))
            {
                new BinaryFormatter().Serialize(stream, cart);
            }
            _client.Submit(cart.Items.Count);
        }
    }
}
