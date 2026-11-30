# homelab-diagram - YAML 清单生成 SVG/PNG

Python >=3.11 + PyYAML + Pillow + librsvg。
依赖版本以 uv.lock 为准。

<directory>
icons/ - 自带 glyph 图标与下载的服务图标。
docs/ - 示例图片资源。
</directory>
<config>
build.py - 读取清单、选择主题并绘图。
fetch_icons.py - 下载服务图标。
inventory.yaml - 示例网络事实与脱敏配置。
pyproject.toml - Python 依赖与 uv 配置。
uv.lock - Python 依赖锁文件。
test_accent.py - 主题颜色兼容性回归测试。
README.md - 安装及运行命令。
CLAUDE.md - 网络清单与布局适配说明。
</config>

保持默认深色输出兼容。主题只改变颜色与图标。
修改颜色解析时运行 `uv run python -m unittest test_accent -v`。
修改绘图逻辑后生成并检查 PNG。
只提交当前任务文件，保留用户已有修改。
文件头说明 INPUT、OUTPUT、POS。
[PROTOCOL]: Update this header on change, then check AGENTS.md
