"""开发用静态服务器：在浏览器里用模拟设备调界面，禁用缓存，改完刷新就能看到。

用法：python tools/devserver.py [端口]   （在 OpenA50 目录下运行）
"""
import functools
import http.server
import pathlib
import sys


class NoCacheHandler(http.server.SimpleHTTPRequestHandler):
    def end_headers(self):
        self.send_header("Cache-Control", "no-store")
        super().end_headers()


def main():
    port = int(sys.argv[1]) if len(sys.argv) > 1 else 5178
    web = pathlib.Path(__file__).resolve().parent.parent / "web"
    handler = functools.partial(NoCacheHandler, directory=str(web))
    with http.server.ThreadingHTTPServer(("127.0.0.1", port), handler) as srv:
        print(f"serving {web} on http://127.0.0.1:{port}")
        srv.serve_forever()


if __name__ == "__main__":
    main()
