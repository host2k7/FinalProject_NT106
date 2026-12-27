#!/usr/bin/env bash
# Chạy MỘT lần trên VM Ubuntu: cài Docker, thêm swap, rồi khởi động cụm.
set -euo pipefail
if [ ! -f /swapfile ]; then
    sudo fallocate -l 2G /swapfile
    sudo chmod 600 /swapfile
    sudo mkswap /swapfile
    sudo swapon /swapfile
    echo '/swapfile none swap sw 0 0' | sudo tee -a /etc/fstab >/dev/null
fi
sudo apt-get update
sudo apt-get install -y docker.io docker-compose-v2
exec "$(dirname "$0")/up.sh" "${1:-2}"
