package main

import (
	"bytes"
	"crypto/sha256"
	"encoding/json"
	"fmt"
	"net/http"
	"net/http/httptest"
	"testing"
)

func TestLauncherReleases(t *testing.T) {
	asset := func(tag, label string) updateAsset {
		return updateAsset{
			Name: updateAssetName, Label: label, Size: 42,
			Digest: fmt.Sprintf("sha256:%x", sha256.Sum256(nil)),
			URL:    "https://github.com/" + updateRepository + "/releases/download/" + tag + "/" + updateAssetName,
		}
	}
	server := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		releases := []launcherRelease{
			{Tag: "v0.15.0-beta", Assets: []updateAsset{asset("v0.15.0-beta", "")}},
			{Tag: "v0.16.0-beta.2", Prerelease: true, Assets: []updateAsset{asset("v0.16.0-beta.2", updaterAssetLabel)}},
			{Tag: "v0.16.0-beta.10", Prerelease: true, Assets: []updateAsset{asset("v0.16.0-beta.10", updaterAssetLabel)}},
			{Tag: "v0.15.2", Assets: []updateAsset{asset("v0.15.2", updaterAssetLabel)}},
			{Tag: "v0.17.0", Assets: []updateAsset{asset("v0.17.0", updaterAssetLabel)}},
			{Tag: "v0.18.0", Draft: true, Assets: []updateAsset{asset("v0.18.0", updaterAssetLabel)}},
		}
		releases[0].Assets[0].URL = "https://github.com/KristanLaimon/RLSSDesktop/releases/download/v0.15.0-beta/RLSSDesk.exe"
		releases[4].Assets[0].Digest = ""
		if err := json.NewEncoder(w).Encode(releases); err != nil {
			t.Error(err)
		}
	}))
	defer server.Close()

	releases, err := loadLauncherReleases(t.Context(), server.Client(), server.URL)
	if err != nil {
		t.Fatal(err)
	}
	if len(releases) != 5 || releases[0].Installer.URL != "" {
		t.Fatalf("expected five published releases and no installer without a digest, got %+v", releases)
	}
	legacy := releases[len(releases)-1]
	if legacy.Tag != "v0.15.0-beta" || legacy.Installer.URL == "" || legacy.Installer.Label == updaterAssetLabel {
		t.Fatalf("expected the legacy release to be installable and marked as lacking an updater, got %+v", legacy)
	}
	for _, tc := range []struct{ installed, want string }{
		{"v0.15.0", "v0.15.2"},
		{"v0.15.0-beta", "v0.16.0-beta.10"},
		{"v0.16.0-beta.2", "v0.16.0-beta.10"},
		{"v0.16.0", ""},
	} {
		t.Run(tc.installed, func(t *testing.T) {
			release, err := latestLauncherUpdate(releases, tc.installed)
			if err != nil || release.Tag != tc.want {
				t.Fatalf("update = %q, %v; want %q", release.Tag, err, tc.want)
			}
		})
	}
}

func TestDownloadLauncherUpdate(t *testing.T) {
	payload := []byte("release payload")
	server := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		_, _ = w.Write(payload)
	}))
	defer server.Close()

	asset := updateAsset{URL: server.URL, Size: int64(len(payload)), Digest: fmt.Sprintf("sha256:%x", sha256.Sum256(payload))}
	var downloaded bytes.Buffer
	if err := downloadLauncherUpdate(t.Context(), server.Client(), asset, &downloaded); err != nil || !bytes.Equal(downloaded.Bytes(), payload) {
		t.Fatalf("download = %q, %v", downloaded.Bytes(), err)
	}
	asset.Digest = fmt.Sprintf("sha256:%x", sha256.Sum256(nil))
	if err := downloadLauncherUpdate(t.Context(), server.Client(), asset, &downloaded); err == nil {
		t.Fatal("download with incorrect checksum accepted")
	}
}
