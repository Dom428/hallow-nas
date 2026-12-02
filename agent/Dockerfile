# Hallow NAS agent - no npm packages, just Node's standard library.
FROM node:22-alpine
WORKDIR /app
COPY package.json server.js ./
COPY lib ./lib
# It runs as root inside the container ON PURPOSE: the Docker socket belongs to root on the NAS, and access to it is root-level
# power anyway (that's why container actions are opt-in - see .env.example). Everything else is locked down in
# docker-compose.yml: read-only file system, no capabilities, no new privileges.
ENV NODE_ENV=production PORT=8095 HOST=0.0.0.0 DATA_DIR=/data CONFIG_DIR=/config
EXPOSE 8095
VOLUME /data
HEALTHCHECK --interval=30s --timeout=5s --start-period=5s --retries=3 \
  CMD node -e "fetch('http://127.0.0.1:'+(process.env.PORT||8095)+'/healthz').then(r=>process.exit(r.ok?0:1)).catch(()=>process.exit(1))"
CMD ["node", "server.js"]
