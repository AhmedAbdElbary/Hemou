# Non-root Caddy derived from the digest-pinned upstream image (Apache-2.0).
# Upstream sets a file capability (security.capability = cap_net_bind_service) on /usr/bin/caddy.
# With cap_drop: [ALL] + no-new-privileges, the kernel refuses to exec a binary whose file
# capabilities cannot be granted (EPERM). Hemou listens on unprivileged 8080/8443, so the
# capability is not needed: re-copy the binary (busybox cp does not preserve xattrs).
FROM caddy:2.9-alpine@sha256:b4e3952384eb9524a887633ce65c752dd7c71314d2c2acf98cd5c715aaa534f0

RUN cp /usr/bin/caddy /tmp/caddy \
    && rm /usr/bin/caddy \
    && mv /tmp/caddy /usr/bin/caddy \
    && chmod 0755 /usr/bin/caddy \
    && mkdir -p /data /config \
    && chown -R 1000:1000 /data /config

USER 1000:1000
