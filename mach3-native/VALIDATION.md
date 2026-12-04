# Rocha CNC Receber: validation and release gates

This developer branch is not an installation channel. Do not distribute the unsigned EXE, the validation-only MSIX, or the quarantined V4 ZIP.

## Intended workflow

Select material and parts in Rocha CNC on the phone and tap Usinar. The receiver shows the private job and lets the operator confirm loading into an idle Mach3. Loading is not Cycle Start.

## Items still required for release

1. Verify the Windows build and Defender scan for the same source revision. The receiver must require the Safe Z R2 header and reject rapid X/Y moves until exact-stop retraction has reached the configured safe Z.
2. Obtain an authorized publisher identity. For Store distribution, use the assigned package name, publisher ID and display name from the owner's Partner Center reservation instead of validation placeholders. Do not submit a package until the owner approves the destination and publisher identity. The Store may need certification and a full-trust capability justification.
3. Verify the signature of the distributed package and test loading at the target Mach3 PC while the machine is idle with drives and spindle disabled. Check the intended work coordinates and a three-piece program with Z retraction before the second and third pieces. Verify that no motion starts just by loading.
4. After local verification, the machine operator decides when to perform the supervised test in the shop.

The receiver authenticates directly to the existing Rocha CNC account over HTTPS. It does not store credentials on disk or send them to the assistant. It receives short-lived jobs scoped to that account, and asks for a local confirmation before loading through Mach3's documented LoadFile call.
