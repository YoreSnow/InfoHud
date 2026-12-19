这个目录用来放**你本机游戏**的托管程序集，仓库不会包含它们。

把 `A Dance of Fire and Ice_Data\Managed\` 下的 DLL 复制进来（列表见
`..\docs\BUILDING.md`），然后运行 `build.ps1`。

`.gitignore` 已忽略 `refs\Managed\`（只有这个 README 会被提交），不会把游戏 DLL 误传上去。
