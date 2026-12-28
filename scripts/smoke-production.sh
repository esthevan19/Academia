#!/usr/bin/env bash
set -euo pipefail

# Smoke test somente de leitura: nunca envia POST/PUT/DELETE nem altera dados.
BASE_URL="${1:-https://gymflowfit.runasp.net}"
BASE_URL="${BASE_URL%/}"
failures=0

check() {
  local path="$1" expected="$2" status
  if ! status="$(curl --silent --show-error --location \
    --connect-timeout 8 --max-time 15 \
    --header 'Accept: application/json' \
    --output /dev/null --write-out '%{http_code}' "${BASE_URL}${path}")"; then
    status="erro"
  fi

  if [[ "$status" == "$expected" ]]; then
    printf 'OK: %s respondeu HTTP %s\n' "$path" "$status"
  else
    printf 'FALHA: %s respondeu %s (esperado %s)\n' "$path" "$status" "$expected" >&2
    failures=$((failures + 1))
  fi
}

check '/Account/Login' 200
check '/api/health' 200

# Diagnóstico não bloqueante: informa se o código novo já chegou à hospedagem.
if health_json="$(curl --silent --show-error --location --connect-timeout 8 --max-time 15 \
    --header 'Accept: application/json' "${BASE_URL}/api/health")"; then
  revision="$(printf '%s' "$health_json" | jq -r '.revision // "desconhecida"' 2>/dev/null || echo "desconhecida")"
  echo "Revisão atualmente publicada: $revision"
  echo "Nota: este marcador identifica o código publicado; não comprova o histórico de migrations do banco."
  if [[ "$revision" != "20261228-release-9" ]]; then
    echo "AVISO: hospedagem ainda não está na revisão 20261228-release-9; publique o pacote após validar o schema."
  else
    keys_persisted="$(printf '%s' "$health_json" | jq -r '.dataProtectionKeysPersisted // false' 2>/dev/null || echo false)"
    if [[ "$keys_persisted" == "true" ]]; then
      echo "OK: Data Protection confirma key ring persistido fora de wwwroot."
    else
      echo "FALHA: revisão atual não confirmou chaves Data Protection persistidas." >&2
      failures=$((failures + 1))
    fi
  fi
else
  echo "AVISO: não foi possível ler o marcador de revisão do health check."
fi

privacy_status="$(curl --silent --show-error --location --connect-timeout 8 --max-time 15 \
  --output /dev/null --write-out '%{http_code}' "${BASE_URL}/Home/Privacy" || true)"
if [[ "$privacy_status" == "200" ]]; then
  echo "OK: /Home/Privacy respondeu HTTP 200."
else
  echo "AVISO: /Home/Privacy respondeu $privacy_status; confirme a publicação da revisão atual."
fi
check '/api/members' 401
check '/api/plans' 401
check '/api/sessions' 401
check '/api/workouts' 401
check '/api/me' 401

if ((failures > 0)); then
  echo "Smoke test encontrou ${failures} falha(s). Cheque versão publicada, autenticação e hospedagem." >&2
  exit 1
fi

echo 'Proteção das rotas confirmada (somente acessos sem credenciais).'
