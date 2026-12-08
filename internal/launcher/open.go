//go:build windows

package launcher

import (
	"bufio"
	"crypto/rand"
	"encoding/hex"
	"fmt"
	"os"
	"os/exec"
	"os/signal"
	"path/filepath"

	"golang.org/x/sys/windows"
)

const tunnelBinaryName = "fort-tunnel.exe"

// TunnelBinary returns fort-tunnel.exe from the launcher's own directory.
func TunnelBinary() (string, error) {
	self, err := os.Executable()
	if err != nil {
		return "", fmt.Errorf("cannot locate the launcher: %w", err)
	}
	binary := filepath.Join(filepath.Dir(self), tunnelBinaryName)
	if _, err := os.Stat(binary); err != nil {
		return "", fmt.Errorf("cannot find %s (it must be in the same directory as ftyaml-launcher.exe)", binary)
	}
	return binary, nil
}

func validateConfigPath(path string) (string, error) {
	abs, err := filepath.Abs(path)
	if err != nil {
		return "", fmt.Errorf("cannot resolve the configuration path: %w", err)
	}
	info, err := os.Stat(abs)
	if err != nil {
		return "", fmt.Errorf("cannot read the configuration file: %w", err)
	}
	if info.IsDir() {
		return "", fmt.Errorf("the configuration path is a directory, not a file: %s", abs)
	}
	return abs, nil
}

// Check verifies that the config and the fort-tunnel binary exist. The CLI
// itself performs full YAML validation.
func Check(path string) error {
	if _, err := validateConfigPath(path); err != nil {
		return err
	}
	_, err := TunnelBinary()
	return err
}

// tunnelArgs builds the fort-tunnel command line. Upstream 1.0.5 moved config
// loading under the "run" subcommand.
func tunnelArgs(cfgPath string) []string {
	return []string{"run", "--config", cfgPath}
}

// Open runs fort-tunnel in the current console. This is a console-subsystem
// executable, so double-clicking a .ftyaml file gives fort-tunnel a real
// console for its stdout/stderr.
func Open(path string) error {
	cfgPath, err := validateConfigPath(path)
	if err != nil {
		return err
	}
	tunnel, err := TunnelBinary()
	if err != nil {
		return err
	}

	fmt.Fprintf(os.Stdout, "fort-tunnel configuration: %s\n\n", cfgPath)

	cmd := exec.Command(tunnel, tunnelArgs(cfgPath)...)
	cmd.Dir = filepath.Dir(cfgPath)
	cmd.Stdin = os.Stdin
	cmd.Stdout = os.Stdout
	cmd.Stderr = os.Stderr

	interrupted := make(chan struct{})
	signals := make(chan os.Signal, 1)
	signal.Notify(signals, os.Interrupt)
	go func() {
		<-signals
		close(interrupted)
	}()

	err = cmd.Run()
	signal.Stop(signals)

	if err != nil {
		select {
		case <-interrupted:
			return nil
		default:
		}
		fmt.Fprintf(os.Stderr, "\nfort-tunnel exited unexpectedly: %v\n", err)
		pauseIfConsole()
	}
	return nil
}

func pauseIfConsole() {
	var mode uint32
	if err := windows.GetConsoleMode(windows.Handle(os.Stdin.Fd()), &mode); err != nil {
		return
	}
	fmt.Fprint(os.Stderr, "\nPress Enter to close this window...")
	_, _ = bufio.NewReader(os.Stdin).ReadString('\n')
}

// WriteSecret writes a new 32-byte hexadecimal PSK to path.
func WriteSecret(path string) error {
	var data [32]byte
	if _, err := rand.Read(data[:]); err != nil {
		return fmt.Errorf("failed to generate a random secret: %w", err)
	}
	if err := os.WriteFile(path, []byte(hex.EncodeToString(data[:])+"\n"), 0o600); err != nil {
		return fmt.Errorf("failed to write the secret: %w", err)
	}
	return nil
}
