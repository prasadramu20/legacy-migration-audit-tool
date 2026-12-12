<%@ Page Language="C#" AutoEventWireup="true" CodeBehind="Cart.aspx.cs" Inherits="Shop.Web.CartPage" %>
<!DOCTYPE html>
<html>
<body>
  <form id="form1" runat="server">
    <asp:TextBox ID="Sku" runat="server" />
    <asp:Button ID="Add" runat="server" Text="Add" OnClick="Add_Click" />
    <asp:Label ID="Total" runat="server" />
  </form>
</body>
</html>
