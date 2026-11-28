//go:build windows

// ftyaml-launcher opens a fort-tunnel YAML configuration from Windows
// Explorer. The upstream CLI decides server/client mode from listen.mode.
package main

import (
	"errors"
	"fmt"
	"os"

	"github.com/wevsty/fort-tunnel-setup/internal/launcher"
)

// version is replaced with -ldflags at build time.
var version = "dev"

func main() {
	args := os.Args[1:]
	if len(args) == 0 {
		launcher.ShowError(errors.New("用法：双击 .ftyaml 配置文件，或运行 ftyaml-launcher.exe <配置文件>"))
		os.Exit(2)
	}

	switch args[0] {
	case "--version":
		launcher.ShowInfo("fort-tunnel launcher " + version)
		return
	case "--check":
		if len(args) != 2 {
			os.Exit(2)
		}
		if err := launcher.Check(args[1]); err != nil {
			fmt.Fprintln(os.Stderr, err)
			os.Exit(1)
		}
		return
	case "--generate-secret":
		if len(args) != 2 {
			os.Exit(2)
		}
		if err := launcher.WriteSecret(args[1]); err != nil {
			os.Exit(1)
		}
		return
	}

	if len(args) != 1 {
		launcher.ShowError(errors.New("一次只能打开一个 .ftyaml 配置文件"))
		os.Exit(2)
	}
	if err := launcher.Open(args[0]); err != nil {
		launcher.ShowError(err)
		os.Exit(1)
	}
}
