# Single-owner HTTPS hosting

The default endpoint is local. Remote access is opt-in. Use a private network and a certificate valid for the exact hostname. Keep the TLS private key, owner key and data directory outside the checkout. Create a random key once and store it in your password manager.

```sh
umask 077
openssl rand -hex 32 > owner.key
```

Supply the following environment variables to the standalone binary or container. The HTTPS listener uses the port in Server__Origin, which must differ from the local API port (5288 by default). Use a bare origin without a trailing slash.

```sh
export Server__Origin=https://mail.example.org:8443
export Server__KeyFile=/run/secrets/owner.key
export Server__Certificate=/run/secrets/dispatch.pfx
export Dispatch__DataDirectory=/data
./Dispatch --no-browser
```

If the PKCS#12 certificate is password protected, supply Server__CertificatePassword via private deployment settings. Open the HTTPS origin and enter the owner key. The session cookie is valid for eight hours. Sign out from Settings. Restarting invalidates all sessions and reloads the key. Rate limiting is per instance. Keep the endpoint restricted to trusted clients. Only the host loopback listener accepts OAuth setup and MCP traffic. For a remote-only deployment use IMAP/SMTP and an API key. Do not forward the loopback listener through a proxy.

## Docker

Build from the repository root. Mount /data persistently, writable by the image's non-root app user. Provide a directory readable by that user with the two private files. Keep secrets outside the build context. Publish only the HTTPS port.

```sh
docker build -t dispatch .
docker run --rm -p 8443:8443 -v dispatch-data:/data \
  -v /private/dispatch-secrets:/run/secrets:ro \
  -e Server__Origin=https://mail.example.org:8443 \
  -e Server__KeyFile=/run/secrets/owner.key \
  -e Server__Certificate=/run/secrets/dispatch.pfx \
  -e Server__CertificatePassword dispatch
```

SQLite is the default. See [storage](engineering.md#2-storage) for PostgreSQL. Preserve the data volume even with PostgreSQL because the host stores its protection keys there. Deploy a single replica per database.
