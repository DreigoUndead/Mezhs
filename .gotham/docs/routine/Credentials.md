# MEŽS Credentials

## Responsibility

Provision authenticated provider access for task workspaces.

## Storage

MEŽS stores persistent browser profiles at:

    [storage.root]/connections/[connectionId]/profile

Resolve the storage root and connection IDs from the
effective MEŽS configuration.

## Workspace provisioning

1. Reuse existing workspace profiles.
2. Identify the authorized test profiles for the configured
   account connections.
3. Copy missing profiles into the corresponding workspace
   storage locations.
4. Verify that workspace profiles are excluded from Git
   and independent of the source profiles.

Use inactive, authorized source profiles.

If no usable source exists, establish a dedicated test
profile through interactive authentication and reuse it
for subsequent workspaces.

Verify authentication through actual provider operations
when running the application.

Keep credentials outside tracked files, logs and attachments.
