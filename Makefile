.PHONY: ci
ci:
	git diff --cached --check "$$(git hash-object -t tree /dev/null)"
