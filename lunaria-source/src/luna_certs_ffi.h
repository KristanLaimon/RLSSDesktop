/* SPDX-License-Identifier: MPL-2.0 */
#pragma once

#include "lunaria_os.h"
#include <openssl/err.h>
#include <openssl/pem.h>
#include <openssl/x509.h>

/* Keep the OpenSSL ABI and Lunaria's file redirection at the host boundary. */
struct luna_cert_api {
  const char *(*default_file_env)(void);
  const char *(*default_file)(void);
  FILE *(*open)(const char *, const char *);
  int (*unlink)(const char *);
  X509 *(*read)(FILE *);
  int (*write)(FILE *, const X509 *);
  unsigned long (*legacy_hash)(const X509 *);
  unsigned long (*subject_hash)(const X509 *);
  void (*free)(X509 *);
  void (*clear_error)(void);
};

extern FILE *luna_certs_open_bundle_with(const struct luna_cert_api *);
extern int luna_certs_make_cache_with(const struct luna_cert_api *, FILE *, const char *);

static X509 *read_pem_certificate(FILE *file)
{
  return PEM_read_X509(file, NULL, NULL, NULL);
}

static const struct luna_cert_api cert_api = {
  X509_get_default_cert_file_env, X509_get_default_cert_file,
  luna_file_fopen, luna_file_unlink, read_pem_certificate, PEM_write_X509,
  X509_subject_name_hash_old, X509_subject_name_hash, X509_free, ERR_clear_error,
};

FILE *luna_certs_open_system_bundle(void)
{
  return luna_certs_open_bundle_with(&cert_api);
}

int luna_certs_make_hash_cache(FILE *file, const char *directory)
{
  return luna_certs_make_cache_with(&cert_api, file, directory);
}
