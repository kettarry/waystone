.PHONY: ci build test

# Shared CI gate (kettarry/.github) runs `make ci` on ubuntu-latest without
# installing an SDK, so the build step is best-effort: it runs wherever a
# .NET 10 SDK is present and prints an explicit skip otherwise.
ci:
	git diff --cached --check "$$(git hash-object -t tree /dev/null)"
	@if dotnet --list-sdks 2>/dev/null | grep -q '^10\.'; then \
		echo "dotnet 10 found: building"; \
		dotnet build -c Release Sidekick.sln; \
	else \
		echo "SKIP dotnet build: no .NET 10 SDK on this runner"; \
	fi

build:
	dotnet build -c Release Sidekick.sln

# Tests are Windows-only (WinForms host); run them on a Windows machine.
test:
	dotnet test
