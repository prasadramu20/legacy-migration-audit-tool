# Sample legacy estate

Written for this project. It is deliberately bad code; do not reuse it. Hosts, accounts and passwords are fake.

| Project | Framework | Contains | Builds |
|---|---|---|---|
| Shop.Core | 3.5 | BinaryFormatter, Remoting, AppDomain, Thread.Abort, COM interop, registry, MD5, SQL concatenation, mutable static, empty catch | yes |
| Shop.Web | 4.5 | Web Forms page, in-process session, local file write, unsafe web.config | yes |
| Shop.Services | 4.5 | WCF service | yes |
| Shop.Billing | 4.0 | System.Web and BinaryFormatter use | no: `Vendor.Payments.dll` is deliberately missing |

The old-style project files are what the adapter reads. `samples/build/` compiles the same sources into .NET Framework binaries with the .NET SDK, and copy them into `deployed/` here (not committed) so that a scan also takes the binary path. `Vendor.Payments.dll` is never copied.
