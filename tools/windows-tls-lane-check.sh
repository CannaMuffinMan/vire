#!/bin/sh
# Pass/fail check for the Windows TLS lane. Linux ELF is not PE proof.
# FAIL_BEFORE: rcx password, PersistKeySet unpassworded PKCS#12, exclusive log read.
# PASS_AFTER: r9 password, EphemeralKeySet (no PersistKeySet), Read-SharedText.
set -eu
ROOT=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
cd "$ROOT"
SHA=$(git rev-parse --short=12 HEAD)
fail=0
pe="$ROOT/src/rt-tls-pe.vire"
tls="$ROOT/VireTls.cs"
auth="$ROOT/tools/post-block-auth-windows.ps1"

if grep -F -q "76, 137, 77, 216, 76, 137, 13" "$pe"; then
  echo "PASS pe_tls_listen_password_r9"
else
  echo "FAIL pe_tls_listen_password_r9 (want mov [tls_keyptr], r9 after emitPop2)"
  fail=1
fi
if grep -F -q "76, 137, 77, 208" "$pe" && grep -F -q "4c894dd0" "$ROOT/src/rt-tls-pe-blob.txt"; then
  echo "PASS pe_tls_wrap_hostname_box"
else
  echo "FAIL pe_tls_wrap_hostname_box (want mov [rbp-48], r9 like ELF #160)"
  fail=1
fi
if grep -q 'put true into state at "needWs"' "$ROOT/compile-native.vire"; then
  echo "PASS tls_listen_needWs"
else
  echo "FAIL tls_listen_needWs (PE tls_listen relocates ws_cli)"
  fail=1
fi
if grep -F -q "76, 137, 77, 216, 72, 137, 13" "$pe"; then
  echo "FAIL pe_tls_listen_password_rcx (mov [tls_keyptr], rcx drops the PFX password)"
  fail=1
else
  echo "PASS pe_tls_listen_password_not_rcx"
fi

if grep -q "DeleteImportedKey" "$tls" && grep -q "PersistKeySet" "$tls"; then
  echo "PASS host_persist_only_as_deleted_import"
elif grep -q "PersistKeySet" "$tls"; then
  echo "FAIL host_persistkeyset_without_delete"
  fail=1
else
  echo "PASS host_pem_no_persistkeyset"
fi
if grep -F -q "32769" "$pe" && ! grep -q "emitU32 with image, 65537" "$pe"; then
  echo "PASS pe_pfx_no_persist_exportable"
else
  echo "FAIL pe_pfx_no_persist_exportable (want PKCS12_NO_PERSIST_KEY|CRYPT_EXPORTABLE=32769)"
  fail=1
fi
if grep -F -q "tls_sch44" "$pe" && grep -F -q "tls_sch44" "$ROOT/src/rt-tls.vire"; then
  echo "PASS pe_schannel_dwflags_offset44"
else
  echo "FAIL pe_schannel_dwflags_offset44"
  fail=1
fi
if grep -q "Exportable | X509KeyStorageFlags.EphemeralKeySet" "$tls" && grep -q "return ImportPemThenPfx(certPem, keyPem);" "$tls"; then
  echo "PASS host_pem_ephemeralkeyset"
else
  echo "FAIL host_pem_ephemeralkeyset"
  fail=1
fi
if grep -F -q "85d2740ac6010048ffc1ffca75f6c3" "$pe" && ! grep -F -q "85d27409c6000048ffc1ffc975f7c3" "$pe"; then
  echo "PASS pe_tls_zero_rcx"
else
  echo "FAIL pe_tls_zero_rcx (want mov [rcx],0 / dec edx, not mov [rax],0 / dec ecx)"
  fail=1
fi
if grep -q "CRYPT_STRING_BASE64_ANY" "$pe" && grep -F -q "emitRel with image, fixes, \"tls_plain\"" "$pe"; then
  echo "PASS pe_pem_any_and_hs_outbuf"
else
  echo "FAIL pe_pem_any_and_hs_outbuf"
  fail=1
fi
if grep -q "SslStreamCertificateContext" "$tls" && ! grep -q "UserKeySet" "$tls"; then
  echo "PASS host_schannel_context_no_userkeyset"
else
  echo "FAIL host_schannel_context_no_userkeyset"
  fail=1
fi

if grep -q "Read-SharedText" "$auth" && grep -q 'block-auth-pe.log' "$auth"; then
  echo "PASS post_block_auth_shared_log"
else
  echo "FAIL post_block_auth_shared_log"
  fail=1
fi
if grep -n "ReadAllText(\$outLog)" "$auth" >/dev/null 2>&1; then
  echo "FAIL post_block_auth_exclusive_ReadAllText"
  fail=1
else
  echo "PASS post_block_auth_no_exclusive_ReadAllText"
fi

echo "sha $SHA fail=$fail"
echo "LINUX_ELF_IS_NOT_PE_PROOF"
if [ "$fail" -ne 0 ]; then
  echo "FAIL_BEFORE Windows TLS lane"
  exit 1
fi
echo "PASS_AFTER Windows TLS lane checks"
exit 0
