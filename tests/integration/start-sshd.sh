#!/usr/bin/env bash
# Démarre un serveur OpenSSH jetable pour les tests d'intégration de Quai.Core (Linux, root ou sudo).
# Écrit les variables QUAI_TEST_SSH_* dans le fichier passé en argument (ou sur la sortie standard).
set -euo pipefail

PORT="${QUAI_TEST_SSH_PORT:-2222}"
WORK="${QUAI_TEST_SSH_DIR:-$(mktemp -d)}"
USER_NAME="quaitest"
SUDO=""
if [ "$(id -u)" -ne 0 ]; then SUDO="sudo"; fi

command -v sshd >/dev/null || { $SUDO apt-get update -qq && $SUDO apt-get install -y -qq openssh-server; }
SSHD="$(command -v sshd || echo /usr/sbin/sshd)"

# Utilisateur de test avec un mot de passe aléatoire (jamais stocké dans le dépôt).
PASSWORD="$(head -c 18 /dev/urandom | base64 | tr -d '/+=' | head -c 20)"
if ! id "$USER_NAME" >/dev/null 2>&1; then
  $SUDO useradd --create-home --shell /bin/bash "$USER_NAME"
fi
echo "$USER_NAME:$PASSWORD" | $SUDO chpasswd

# Second groupe : un fichier remplacé doit garder le sien.
SHARED_GROUP="quaipartage"
$SUDO groupadd -f "$SHARED_GROUP"
$SUDO usermod -aG "$SHARED_GROUP" "$USER_NAME"

mkdir -p "$WORK"
chmod 755 "$WORK"

# Clés d'hôte : deux jeux, pour simuler un changement d'empreinte.
ssh-keygen -q -t ed25519 -N "" -f "$WORK/host_ed25519"
ssh-keygen -q -t ed25519 -N "" -f "$WORK/host_ed25519_alt"

# Clés client : une sans passphrase, une chiffrée.
PASSPHRASE="$(head -c 18 /dev/urandom | base64 | tr -d '/+=' | head -c 16)"
ssh-keygen -q -t ed25519 -N "" -f "$WORK/client_plain" -C "quai-test-plain"
ssh-keygen -q -t ed25519 -N "$PASSPHRASE" -f "$WORK/client_encrypted" -C "quai-test-encrypted"
ssh-keygen -q -t rsa -b 3072 -N "" -f "$WORK/client_rsa" -C "quai-test-rsa"
chmod 600 "$WORK"/client_plain "$WORK"/client_encrypted "$WORK"/client_rsa
HOME_DIR="$(getent passwd "$USER_NAME" | cut -d: -f6)"
$SUDO install -d -m 700 -o "$USER_NAME" -g "$USER_NAME" "$HOME_DIR/.ssh"
cat "$WORK/client_plain.pub" "$WORK/client_encrypted.pub" "$WORK/client_rsa.pub" | $SUDO tee "$HOME_DIR/.ssh/authorized_keys" >/dev/null
$SUDO chown "$USER_NAME:$USER_NAME" "$HOME_DIR/.ssh/authorized_keys"
$SUDO chmod 600 "$HOME_DIR/.ssh/authorized_keys"

# Fichiers que le compte de test peut modifier sans pouvoir les remplacer par un équivalent : il ne peut pas en reprendre le
# propriétaire (le premier) ou le groupe (le second), et le troisième est monté seul, comme « docker run -v site.conf:… ».
# Le premier est ouvert à tous plutôt qu'à un groupe : une ACL par défaut sur /home (machines du CI) peut retirer l'écriture
# au groupe sans que « 664 » le montre.
RIGHTS_DIR="$HOME_DIR/droits"
$SUDO install -d -m 755 -o "$USER_NAME" -g "$USER_NAME" "$RIGHTS_DIR"
MOUNTED_FILE="$RIGHTS_DIR/monte.conf"
echo ancien | $SUDO tee "$RIGHTS_DIR/autre-proprietaire.conf" "$RIGHTS_DIR/autre-groupe.conf" "$MOUNTED_FILE" >/dev/null
$SUDO chown root:root "$RIGHTS_DIR/autre-proprietaire.conf"
$SUDO chmod 666 "$RIGHTS_DIR/autre-proprietaire.conf"
$SUDO chown "$USER_NAME:root" "$RIGHTS_DIR/autre-groupe.conf"
$SUDO chmod 640 "$RIGHTS_DIR/autre-groupe.conf"
$SUDO chown "$USER_NAME:$USER_NAME" "$MOUNTED_FILE"
$SUDO chmod 644 "$MOUNTED_FILE"

write_config() { # $1 = fichier, $2 = port, $3 = clé d'hôte, $4 = requêtes SFTP refusées (aucune par défaut)
  cat > "$1" <<CONF
Port $2
ListenAddress 127.0.0.1
HostKey $3
PidFile $WORK/$(basename "$1").pid
PasswordAuthentication yes
KbdInteractiveAuthentication no
PubkeyAuthentication yes
UsePAM no
PermitRootLogin no
AllowUsers $USER_NAME
MaxStartups 100:30:200
MaxAuthTries 10
Subsystem sftp internal-sftp${4:+ -P $4}
LogLevel ERROR
CONF
  # OpenSSH >= 9.8 pénalise les adresses qui échouent à s'authentifier ; les tests provoquent
  # volontairement des échecs (mauvais mot de passe, clé inconnue), on désactive donc ce mécanisme ici.
  if $SUDO "$SSHD" -t -f "$1" -o PerSourcePenalties=no >/dev/null 2>&1; then
    echo "PerSourcePenalties no" >> "$1"
  fi
}

# Plusieurs serveurs sur la même machine :
# - un qui présente une autre clé d'hôte ;
# - un sans l'extension SFTP « posix-rename » (renommage qui remplace d'un coup), comme bien des serveurs autres qu'OpenSSH ;
# - un qui refuse tout renommage (serveur de dépôt verrouillé) ;
# - un qui ouvre les fichiers mais refuse ce qu'on y écrit (quota atteint, taille limitée).
ALT_PORT=$((PORT + 1))
BASIC_PORT=$((PORT + 2))
NO_RENAME_PORT=$((PORT + 3))
NO_WRITE_PORT=$((PORT + 4))
$SUDO mkdir -p /run/sshd
write_config "$WORK/sshd_config" "$PORT" "$WORK/host_ed25519"
write_config "$WORK/sshd_config_alt" "$ALT_PORT" "$WORK/host_ed25519_alt"
write_config "$WORK/sshd_config_basic" "$BASIC_PORT" "$WORK/host_ed25519" posix-rename
write_config "$WORK/sshd_config_no_rename" "$NO_RENAME_PORT" "$WORK/host_ed25519" posix-rename,rename
write_config "$WORK/sshd_config_no_write" "$NO_WRITE_PORT" "$WORK/host_ed25519" write
ssh -V 2>&1 | sed 's/^/Serveur de test : /' >&2
# Le montage n'existe que pour ce serveur (espace de noms à part) et disparaît avec lui.
if ! $SUDO unshare --mount sh -c 'mount --bind "$1" "$1" && exec "$2" -f "$3"' sh "$MOUNTED_FILE" "$SSHD" "$WORK/sshd_config"; then
  # Conteneur sans le droit de monter : le test de ce fichier est ignoré, les autres tournent.
  $SUDO rm "$MOUNTED_FILE"
  $SUDO "$SSHD" -f "$WORK/sshd_config"
fi
$SUDO "$SSHD" -f "$WORK/sshd_config_alt"
$SUDO "$SSHD" -f "$WORK/sshd_config_basic"
$SUDO "$SSHD" -f "$WORK/sshd_config_no_rename"
$SUDO "$SSHD" -f "$WORK/sshd_config_no_write"

OUT="${1:-/dev/stdout}"
{
  echo "QUAI_TEST_SSH_HOST=127.0.0.1"
  echo "QUAI_TEST_SSH_PORT=$PORT"
  echo "QUAI_TEST_SSH_ALT_PORT=$ALT_PORT"
  echo "QUAI_TEST_SSH_BASIC_PORT=$BASIC_PORT"
  echo "QUAI_TEST_SSH_NO_RENAME_PORT=$NO_RENAME_PORT"
  echo "QUAI_TEST_SSH_NO_WRITE_PORT=$NO_WRITE_PORT"
  echo "QUAI_TEST_SSH_USER=$USER_NAME"
  echo "QUAI_TEST_SSH_GROUP=$SHARED_GROUP"
  echo "QUAI_TEST_SSH_PASSWORD=$PASSWORD"
  echo "QUAI_TEST_SSH_KEY=$WORK/client_plain"
  echo "QUAI_TEST_SSH_KEY_RSA=$WORK/client_rsa"
  echo "QUAI_TEST_SSH_KEY_ENCRYPTED=$WORK/client_encrypted"
  echo "QUAI_TEST_SSH_KEY_PASSPHRASE=$PASSPHRASE"
} >> "$OUT"
