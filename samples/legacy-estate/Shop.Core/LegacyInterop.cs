using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Shop.Core
{
    [ComImport]
    [Guid("00000000-1111-2222-3333-444444444444")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ILegacyPrinter
    {
        void Print(string text);
    }

    public class LegacyInterop
    {
        public string ReadInstallPath()
        {
            using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\ExampleShop"))
            {
                return key == null ? null : (string)key.GetValue("InstallPath");
            }
        }
    }
}
