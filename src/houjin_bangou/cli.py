"""houjin コマンド（C# 版 HoujinBangou.Cli の移植。コマンドは移植しながら追加する）。"""

from __future__ import annotations

import argparse
import sys
from collections.abc import Sequence

from houjin_bangou import ATTRIBUTION, __version__

EXIT_OK = 0
EXIT_ERROR = 1
EXIT_USAGE = 2
EXIT_NO_APP_ID = 3


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        prog="houjin",
        description="国税庁 法人番号システム Web-API (Ver.4) の結果や一括ファイルを JSON / CSV で出力します。",
        epilog=f"出典: {ATTRIBUTION}",
    )
    parser.add_argument("--version", action="version", version=f"houjin {__version__}")
    parser.add_subparsers(dest="command", metavar="<command>")
    return parser


def main(argv: Sequence[str] | None = None) -> int:
    parser = build_parser()
    args = parser.parse_args(argv)
    if args.command is None:
        parser.print_help(sys.stderr)
        return EXIT_USAGE
    return EXIT_OK  # pragma: no cover - コマンドは今後追加する


if __name__ == "__main__":  # pragma: no cover
    sys.exit(main())
