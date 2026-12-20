FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /App

# Copy everything
COPY . ./
# Restore as distinct layers
RUN dotnet restore
# Build and publish a release
RUN dotnet publish -o out

# Build runtime image
FROM dhi.io/dotnet:10-alpine3.22
WORKDIR /App
COPY --from=build /App/out .

# Create a non-root user and a data directory owned by that user.
# The entrypoint re-chowns /data at startup so bind-mounted host
# folders (which may be owned by root) become writable by appuser.
RUN apk add --no-cache su-exec \
    && addgroup -S appgroup && adduser -S appuser -G appgroup \
    && mkdir -p /data && chown appuser:appgroup /data

COPY entrypoint.sh /entrypoint.sh
RUN chmod +x /entrypoint.sh

ENTRYPOINT ["/entrypoint.sh"]