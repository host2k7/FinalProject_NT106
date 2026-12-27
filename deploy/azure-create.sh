#!/usr/bin/env bash
# Chạy trên máy của bạn (cần Azure CLI, đã `az login`): tạo VM và mở cổng.
# Đổi vùng/cỡ máy: LOCATION=eastasia SIZE=Standard_B2als_v2 ./azure-create.sh
set -euo pipefail
RG=${RG:-chat-rg}
VM=${VM:-chat-vm}
LOCATION=${LOCATION:-southeastasia}
SIZE=${SIZE:-Standard_B2ats_v2}

az group create -n "$RG" -l "$LOCATION" -o none
az vm create -g "$RG" -n "$VM" --image Ubuntu2404 --size "$SIZE" \
    --admin-username azureuser --generate-ssh-keys --public-ip-sku Standard -o none
az vm open-port -g "$RG" -n "$VM" --port 9999 --priority 1001 -o none
az vm open-port -g "$RG" -n "$VM" --port 10000 --priority 1002 -o none
ip=$(az vm show -d -g "$RG" -n "$VM" --query publicIps -o tsv)
echo "IP VM: $ip"
echo "Tiếp theo: ssh azureuser@$ip, clone repo, rồi chạy deploy/setup-vm.sh"
