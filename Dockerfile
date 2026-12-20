FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /App

# Copy everything
COPY . ./
# Restore as distinct layers
RUN dotnet restore
# Build and publish a release
RUN dotnet publish -o out

# Create a non-root user in the SDK image (which has a shell).
# UID/GID 10001 is used so the host data folder can be pre-chowned
# to match (Synology: chown 10001 /volume1/docker/pop3/data).
RUN addgroup --gid 10001 appgroup \
    && adduser --uid 10001 --system --no-create-home --ingroup appgroup appuser \
    && mkdir /datadir

# Build runtime image
# dhi.io is a hardened Alpine image with no shell — only COPY/USER/ENTRYPOINT work here.
FROM dhi.io/dotnet:10-alpine3.22
# Bring user/group definitions across so USER can reference by name
COPY --from=build /etc/passwd /etc/passwd
COPY --from=build /etc/group /etc/group
WORKDIR /App
COPY --from=build --chown=10001:10001 /App/out .
# Pre-create /data mount point owned by appuser.
# When a host folder is bind-mounted over /data it must also be
# accessible by UID 10001 (one-time: chown 10001 <host-folder>).
COPY --from=build --chown=10001:10001 /datadir /data
USER 10001
ENTRYPOINT ["dotnet", "pop3-forwarder.dll"]
