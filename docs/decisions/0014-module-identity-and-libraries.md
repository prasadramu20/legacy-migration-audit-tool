# 0014: Shared assembly names and third-party DLLs

Date: 2026-12-11. Status: accepted.

## Decision

- A module is still known by its assembly name. Where several projects build the same name, each is a module of its own, keyed and named with its folder.
- A DLL without source is audited unless there is a reason to call it third-party: `thirdParty` in `audit.yml`, a well known library name, or a library folder (`lib`, `vendor` and so on) and a name that starts unlike every project's. `firstParty` in `audit.yml` overrides.
- A third-party DLL is listed with the packages, as are DLLs a project refers to by path and that were not read. It has no findings, score or wave.

## Details

- Folder paths enter an ID only where the name alone would merge two modules, so other IDs and fingerprints do not change. Moving or adding such a project does change them.
- A binary with a shared name is matched to the project whose folder holds it. Otherwise it is reported as not analysed.
- Findings with the same rule, name, match and lines in several modules are listed once, naming the modules. Each module still counts them in its score.

## Rejected

- Path in every module ID: stable fingerprints would break whenever a folder is renamed.
- Every DLL without source as third-party: reading an estate's own binaries is a main use of the tool.
