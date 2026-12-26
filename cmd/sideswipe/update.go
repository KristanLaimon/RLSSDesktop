package main

import (
	"cmp"
	"context"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"fmt"
	"io"
	"net/http"
	"regexp"
	"slices"
	"strings"
)

const (
	updateRepository    = "KristanLaimon/RLSSDesktop"
	updateAssetName     = "RLSSDesk.exe"
	firstUpdaterVersion = "v0.16.0-beta"
	maxUpdateSize       = 512 << 20
	releasesPerPage     = 100
)

// build.ps1 sets the comparison version without the local build suffix.
var launcherUpdateVersion string

var releaseTagPattern = regexp.MustCompile(`^v(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(?:-([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?$`)
var releaseDigestPattern = regexp.MustCompile(`^sha256:[0-9a-f]{64}$`)

type launcherRelease struct {
	Tag        string        `json:"tag_name"`
	Notes      string        `json:"body"`
	Draft      bool          `json:"draft"`
	Prerelease bool          `json:"prerelease"`
	Assets     []updateAsset `json:"assets"`
	Installer  updateAsset   `json:"-"`
}

type updateAsset struct {
	Name   string `json:"name"`
	Size   int64  `json:"size"`
	Digest string `json:"digest"`
	URL    string `json:"browser_download_url"`
}

func loadLauncherReleases(ctx context.Context, client *http.Client, endpoint string) ([]launcherRelease, error) {
	var published []launcherRelease
	for page := 1; ; page++ {
		req, err := http.NewRequestWithContext(ctx, http.MethodGet, fmt.Sprintf("%s?per_page=%d&page=%d", endpoint, releasesPerPage, page), nil)
		if err != nil {
			return nil, err
		}
		req.Header.Set("Accept", "application/vnd.github+json")
		res, err := client.Do(req)
		if err != nil {
			return nil, err
		}
		var releases []launcherRelease
		if res.StatusCode == http.StatusOK {
			err = json.NewDecoder(io.LimitReader(res.Body, 16<<20)).Decode(&releases)
		} else {
			err = fmt.Errorf("GitHub releases returned %s", res.Status)
		}
		res.Body.Close()
		if err != nil {
			return nil, err
		}
		for _, release := range releases {
			if release.Draft || releaseVersion(release.Tag) == nil {
				continue
			}
			expectedURL := "https://github.com/" + updateRepository + "/releases/download/" + release.Tag + "/" + updateAssetName
			for _, candidate := range release.Assets {
				if candidate.Name == updateAssetName && candidate.URL == expectedURL && candidate.Size > 0 &&
					candidate.Size <= maxUpdateSize && releaseDigestPattern.MatchString(candidate.Digest) {
					release.Installer = candidate
					break
				}
			}
			published = append(published, release)
		}
		if len(releases) < releasesPerPage {
			break
		}
	}
	slices.SortStableFunc(published, func(a, b launcherRelease) int {
		return compareReleaseVersions(releaseVersion(b.Tag), releaseVersion(a.Tag))
	})
	return published, nil
}

func latestLauncherUpdate(releases []launcherRelease, installed string) (launcherRelease, error) {
	current := releaseVersion(installed)
	if current == nil {
		return launcherRelease{}, fmt.Errorf("update requires a versioned launcher build")
	}
	for _, release := range releases {
		version := releaseVersion(release.Tag)
		if release.Installer.URL != "" && !release.Prerelease && release.hasUpdater() &&
			compareReleaseVersions(version, current) > 0 {
			return release, nil
		}
	}
	return launcherRelease{}, nil
}

func (release launcherRelease) hasUpdater() bool {
	version := releaseVersion(release.Tag)
	return version != nil && compareReleaseVersions(version, releaseVersion(firstUpdaterVersion)) >= 0
}

func downloadLauncherUpdate(ctx context.Context, client *http.Client, asset updateAsset, destination io.Writer) error {
	req, err := http.NewRequestWithContext(ctx, http.MethodGet, asset.URL, nil)
	if err != nil {
		return err
	}
	res, err := client.Do(req)
	if err != nil {
		return err
	}
	defer res.Body.Close()
	if res.StatusCode != http.StatusOK {
		return fmt.Errorf("GitHub download returned %s", res.Status)
	}
	hash := sha256.New()
	size, err := io.Copy(io.MultiWriter(destination, hash), io.LimitReader(res.Body, asset.Size+1))
	if err != nil {
		return err
	}
	if size != asset.Size || "sha256:"+hex.EncodeToString(hash.Sum(nil)) != asset.Digest {
		return fmt.Errorf("download does not match the GitHub release checksum")
	}
	return nil
}

func releaseVersion(tag string) []string {
	if tag == "v0.14-Beta-2" {
		tag = "v0.14.0-beta.2"
	}
	match := releaseTagPattern.FindStringSubmatch(tag)
	if match == nil {
		return nil
	}
	for identifier := range strings.SplitSeq(match[4], ".") {
		if len(identifier) > 1 && identifier[0] == '0' && numericIdentifier(identifier) {
			return nil
		}
	}
	return match[1:]
}

func compareReleaseVersions(a, b []string) int {
	for i := range 3 {
		if order := compareNumericIdentifiers(a[i], b[i]); order != 0 {
			return order
		}
	}
	if a[3] == "" || b[3] == "" {
		return cmp.Compare(b[3], a[3])
	}
	aPre, bPre := strings.Split(a[3], "."), strings.Split(b[3], ".")
	for i := range min(len(aPre), len(bPre)) {
		x, y := aPre[i], bPre[i]
		var order int
		switch {
		case numericIdentifier(x) && numericIdentifier(y):
			order = compareNumericIdentifiers(x, y)
		case numericIdentifier(x):
			order = -1
		case numericIdentifier(y):
			order = 1
		default:
			order = cmp.Compare(x, y)
		}
		if order != 0 {
			return order
		}
	}
	return cmp.Compare(len(aPre), len(bPre))
}

func compareNumericIdentifiers(a, b string) int {
	if order := cmp.Compare(len(a), len(b)); order != 0 {
		return order
	}
	return cmp.Compare(a, b)
}

func numericIdentifier(value string) bool {
	return strings.Trim(value, "0123456789") == ""
}
