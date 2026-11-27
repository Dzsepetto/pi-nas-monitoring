#!/bin/bash

set -e

APP_NAME="pi-admin-api"
SOURCE_DIR="/home/bencedmin/deploy/api/publish"
TARGET_ROOT="/admin/pi-admin-api"
TARGET_DIR="$TARGET_ROOT/publish"
SERVICE_SETUP_SCRIPT="$TARGET_ROOT/service-setup.sh"
SERVICE_USER="bencedmin"

echo "===== Pi Admin API Deploy ====="

echo "Validating published application..."

if [ ! -d "$SOURCE_DIR" ]; then
    echo "ERROR: Source directory not found."
    exit 1
fi

if [ ! -f "$SOURCE_DIR/$APP_NAME" ]; then
    echo "ERROR: Application executable not found."
    exit 1
fi

if [ ! -f "$SOURCE_DIR/.env" ]; then
    echo "ERROR: Published .env file not found."
    exit 1
fi

if [ ! -f "$SERVICE_SETUP_SCRIPT" ]; then
    echo "ERROR: Service setup script not found."
    exit 1
fi

echo "Stopping existing API service..."

if systemctl cat "$APP_NAME.service" > /dev/null 2>&1; then
    sudo systemctl stop "$APP_NAME"
fi

echo "Removing old publish directory..."
sudo rm -rf "$TARGET_DIR"

echo "Creating target directory..."
sudo mkdir -p "$TARGET_ROOT"

echo "Moving new publish directory..."
sudo mv "$SOURCE_DIR" "$TARGET_DIR"

echo "Setting executable permissions..."
sudo chmod +x "$TARGET_DIR/$APP_NAME"

echo "Securing .env file..."
sudo chown "$SERVICE_USER" "$TARGET_DIR/.env"
sudo chmod 600 "$TARGET_DIR/.env"

echo "Published .env file preserved."

echo "Setting up systemd service..."

cd "$TARGET_ROOT"

chmod +x "$SERVICE_SETUP_SCRIPT"
"$SERVICE_SETUP_SCRIPT"

echo "API deploy completed."