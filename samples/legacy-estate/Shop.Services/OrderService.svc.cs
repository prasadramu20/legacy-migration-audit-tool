using System.ServiceModel;
using Shop.Core;

namespace Shop.Services
{
    [ServiceContract]
    public interface IOrderService
    {
        [OperationContract]
        string Checksum(string order);
    }

    public class OrderService : IOrderService
    {
        public string Checksum(string order)
        {
            return new CartStore().Checksum(order);
        }
    }
}
