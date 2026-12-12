// Stand-in for a third-party library the sample estate does not ship.
// It exists only so that Shop.Billing can be compiled. Never copy its DLL into the estate.
namespace Vendor.Payments
{
    public class PaymentGatewayBase { }

    public class PaymentClient
    {
        public void Submit(int itemCount) { }
    }
}
