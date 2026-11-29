#!/bin/bash

set -e

SERVICE_NAME="pi-admin-api"
APP_DIR="/admin/pi-admin-api/publish"
EXECUTABLE_PATH="$APP_DIR/pi-admin-api"
SERVICE_USER="bencedmin"
ASPNETCORE_ENVIRONMENT="Production"
ASPNETCORE_URLS="http://0.0.0.0:5000"

echo "===== Pi Admin API Service Setup ====="

echo "Creating systemd service..."

sudo tee "/etc/systemd/system/$SERVICE_NAME.service" > /dev/null <<EOF
[Unit]
Description=Pi Admin API
After=network.target

[Service]
WorkingDirectory=$APP_DIR
ExecStart=$EXECUTABLE_PATH
Restart=always
RestartSec=5
User=$SERVICE_USER
Environment=ASPNETCORE_ENVIRONMENT=$ASPNETCORE_ENVIRONMENT
Environment=ASPNETCORE_URLS=$ASPNETCORE_URLS

[Install]
WantedBy=multi-user.target
EOF

echo "Reloading systemd..."
sudo systemctl daemon-reload

echo "Enabling service..."
sudo systemctl enable "$SERVICE_NAME"

echo "Restarting service..."
sudo systemctl restart "$SERVICE_NAME"

echo "Checking service status..."

for ((i=1; i<=10; i++)); do
    sleep 1

    if ! sudo systemctl is-active --quiet "$SERVICE_NAME"; then
        echo "ERROR: API service failed to start."

        sudo systemctl status "$SERVICE_NAME" --no-pager -l || true
        sudo journalctl -u "$SERVICE_NAME" -n 30 --no-pager || true

        exit 1
    fi
done

echo "Checking API HTTP availability..."

if ! curl --fail --silent --show-error --max-time 10 \
    http://127.0.0.1:5000/swagger/index.html > /dev/null; then

    echo "ERROR: API HTTP endpoint is unavailable."
    exit 1
fi

echo "Systemd service installed and started successfully."