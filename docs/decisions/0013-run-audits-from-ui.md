# 0013: Audits can be started from the web interface

Date: 2026-12-11. Status: accepted. Changes "The UI only reads" in [0012](0012-ui-in-v0.2.md).

## Decision

The web interface can scan and analyze a folder of the machine it runs on. Audited code is still only read ([0001](0001-audit-only.md)); what is written is the audit database.

## Details

- `ui` makes a random key at each start and prints it in the address. Starting an audit, reading its status and listing folders need it, in a header. Reading results does not, as before.
- The key keeps another user of the machine from using the tool to read your files. The header, with the loopback `Host` and `Origin` checks, keeps web pages elsewhere out.
- The only accepted `POST` is the one that starts an audit. One audit runs at a time.
- An `audit.yml` in the audited folder is used and stays untrusted. Another settings file can only be passed on the command line.
- The database no longer has to exist when `ui` starts.

## Rejected

- No key: any local user could audit any folder the person running the tool can read.
- The browser's folder dialog: it does not give the server a path.
- Uploading the code: it is already on this machine.
