#!/usr/bin/env bash
# Prepara a sessão do Claude Code na nuvem (claude.ai/code) para o port de Windows:
# instala o SDK do .NET 8 se ele não existir e o deixa no PATH da sessão.
# Chamado pelo gancho SessionStart de .claude/settings.json, e só roda na nuvem
# (CLAUDE_CODE_REMOTE=true). No Mac do titular não faz nada.
set -euo pipefail

[ "${CLAUDE_CODE_REMOTE:-}" = "true" ] || exit 0

DOTNET_DIR="$HOME/.dotnet"
if ! command -v dotnet >/dev/null 2>&1 && [ ! -x "$DOTNET_DIR/dotnet" ]; then
  echo "Instalando o SDK do .NET 8 em $DOTNET_DIR"
  curl -fsSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
  bash /tmp/dotnet-install.sh --channel 8.0 --install-dir "$DOTNET_DIR"
fi

# Deixa o dotnet visível nos comandos seguintes da sessão.
if [ -n "${CLAUDE_ENV_FILE:-}" ] && [ -x "$DOTNET_DIR/dotnet" ]; then
  {
    echo "export DOTNET_ROOT=\"$DOTNET_DIR\""
    echo "export PATH=\"$DOTNET_DIR:\$PATH\""
    echo "export DOTNET_CLI_TELEMETRY_OPTOUT=1"
  } >> "$CLAUDE_ENV_FILE"
fi

# Baixa os pacotes uma vez, para os testes da sessão não esperarem a rede.
cd "$(dirname "$0")/.."
PATH="$DOTNET_DIR:$PATH" dotnet restore tests/AulaCast.Core.Tests --nologo >/dev/null || true
