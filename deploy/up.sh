#!/usr/bin/env bash
# Chạy cụm server. Cách dùng: ./up.sh [số app server, mặc định 3]
set -euo pipefail
cd "$(dirname "$0")"
replicas=${1:-3}
docker=(docker)
docker info >/dev/null 2>&1 || docker=(sudo docker)

if [ ! -f .env ]; then
    echo "Dán chuỗi kết nối SQL (Enter để dùng SQL Server kèm theo):"
    read -r conn
    umask 077
    if [ -z "$conn" ]; then
        pass="Aa1-$(od -An -N12 -tx1 /dev/urandom | tr -d ' \n')"
        printf "SA_PASSWORD='%s'\n" "$pass" > .env
        conn="Server=db,1433;Database=ChatApp;User ID=sa;Password=$pass;Encrypt=True;TrustServerCertificate=True"
    fi
    printf "CHATAPP_SQL_CONNECTION='%s'\n" "$conn" >> .env
fi

# Quên mật khẩu: Gmail gửi OTP (Enter để bỏ qua).
if ! grep -q '^CHATAPP_SMTP_EMAIL=' .env; then
    read -rp "Gmail gửi OTP: " mail
    read -rsp "App Password: " app; echo
    printf "CHATAPP_SMTP_EMAIL='%s'\nCHATAPP_SMTP_APP_PASSWORD='%s'\n" "$mail" "$app" >> .env
fi

# Chứng chỉ TLS tự ký cho quên mật khẩu, tạo một lần.
mkdir -p certs
if [ ! -f certs/reset.pfx ]; then
    pfx=$(od -An -N16 -tx1 /dev/urandom | tr -d ' \n')
    (umask 077
     openssl req -x509 -newkey rsa:2048 -nodes -days 365 -subj /CN=chatapp -keyout certs/key.pem -out certs/cert.pem 2>/dev/null
     openssl pkcs12 -export -inkey certs/key.pem -in certs/cert.pem -out certs/reset.pfx -passout "pass:$pfx"
     rm certs/key.pem)
    sed -i '/^CHATAPP_RESET_CERT_PASSWORD=/d' .env
    printf "CHATAPP_RESET_CERT_PASSWORD='%s'\n" "$pfx" >> .env
fi

# Khóa RSA: server.pem cho Client <-> Server, bus.pem cho Server <-> Redis. Tạo một lần.
for name in server bus; do
    [ -f "certs/$name.pem" ] ||
        (umask 077; openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:2048 -out "certs/$name.pem" 2>/dev/null)
done

profile=()
if grep -q '^SA_PASSWORD=' .env; then
    profile=(--profile db)
    ram=$(awk '/MemTotal/ {print int($2/1024)}' /proc/meminfo)
    [ "$ram" -ge 3500 ] || { echo "SQL Server kèm theo cần máy từ 4 GB RAM. Xoá .env và dùng DB ngoài."; exit 1; }
fi

"${docker[@]}" compose "${profile[@]}" up -d --build --scale app="$replicas"
"${docker[@]}" compose "${profile[@]}" ps
echo "Đặt trên máy chạy client:"
echo "CHATAPP_SERVER_KEY_SHA256=$(openssl pkey -in certs/server.pem -pubout -outform der | sha256sum | cut -c1-64)"
echo "CHATAPP_RESET_CERT_SHA256=$(openssl x509 -in certs/cert.pem -outform der | sha256sum | cut -c1-64)"
