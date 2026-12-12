using System;
using System.IO;
using System.Web.UI;
using System.Web.UI.WebControls;
using Shop.Core;

namespace Shop.Web
{
    public partial class CartPage : Page
    {
        protected TextBox Sku;
        protected Button Add;
        protected Label Total;

        protected void Add_Click(object sender, EventArgs e)
        {
            Cart cart = (Cart)Session["cart"] ?? new Cart();
            cart.Items.Add(Sku.Text);
            Session["cart"] = cart;
            CartStore.Cache[Session.SessionID] = cart;
            File.AppendAllText(Server.MapPath("~/App_Data/cart.log"), Sku.Text + Environment.NewLine);
            Total.Text = cart.Items.Count.ToString();
        }
    }
}
