# 经验沉淀库

> 此文件由 `lesson-learned` Skill 自动维护。
> 存放历史错误及避免方法，供每次任务前参考。

## 使用方式

每次任务开始前，AI 应快速浏览此文件，检查当前任务是否涉及已记录的错误场景。

---

## 错误记录

### 错误 1: 在 PowerShell 环境中使用 cmd.exe 命令
- **场景**: 执行文件复制/移动等 shell 操作时
- **错误表现**: 连续使用了 `xcopy`、`copy` 等 cmd.exe 专有命令，在 PowerShell 环境下执行失败或行为异常，浪费多次工具调用才切换到正确命令
- **正确做法**: 运行环境为 PowerShell，必须使用 PowerShell 原生命令：`Copy-Item` 替代 `copy/xcopy`、`Move-Item` 替代 `move`、`Remove-Item` 替代 `del/rm`、`New-Item` 替代 `mkdir`、`Set-Location` 替代 `cd` 等。禁止使用 cmd.exe 命令
- **记录时间**: 2026-05-02
