using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization.Formatters.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Shop.Core
{
    [Serializable]
    public class Cart
    {
        public List<string> Items = new List<string>();
    }

    public class CartStore
    {
        public static Dictionary<string, Cart> Cache = new Dictionary<string, Cart>();

        public void Save(string path, Cart cart)
        {
            using (FileStream stream = File.Create(path))
            {
                BinaryFormatter formatter = new BinaryFormatter();
                formatter.Serialize(stream, cart);
            }
        }

        public string Checksum(string value)
        {
            using (MD5 md5 = MD5.Create())
            {
                return Convert.ToBase64String(md5.ComputeHash(Encoding.UTF8.GetBytes(value)));
            }
        }

        public void TryDelete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception)
            {
            }
        }
    }
}
