//go:build windows

package launcher

import (
	"os"
	"path/filepath"
	"reflect"
	"testing"
)

func TestTunnelArgs(t *testing.T) {
	cfg := filepath.Join(`C:\Program Files\fort-tunnel\services`, "service.yaml")
	got := tunnelArgs(cfg)
	want := []string{"run", "--config", cfg}
	if !reflect.DeepEqual(got, want) {
		t.Fatalf("tunnelArgs() = %q, want %q", got, want)
	}
}

func TestWriteSecret(t *testing.T) {
	path := filepath.Join(t.TempDir(), "secret.txt")
	if err := WriteSecret(path); err != nil {
		t.Fatal(err)
	}
	data, err := os.ReadFile(path)
	if err != nil {
		t.Fatal(err)
	}
	if got := len(string(data)) - 1; got != 64 {
		t.Fatalf("secret length = %d, want 64 hex characters", got)
	}
}

func TestCheckMissingFile(t *testing.T) {
	if err := Check(filepath.Join(t.TempDir(), "missing.ftyaml")); err == nil {
		t.Fatal("expected an error for a missing config file")
	}
}

func TestCheckDirectory(t *testing.T) {
	if err := Check(t.TempDir()); err == nil {
		t.Fatal("expected an error for a directory path")
	}
}
