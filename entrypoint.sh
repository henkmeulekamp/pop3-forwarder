#!/bin/sh
# Fix ownership of the data directory at startup so the bind-mounted
# host folder (typically owned by root) is writable by appuser.
chown -R appuser:appgroup /data
exec su-exec appuser dotnet /App/pop3-forwarder.dll
