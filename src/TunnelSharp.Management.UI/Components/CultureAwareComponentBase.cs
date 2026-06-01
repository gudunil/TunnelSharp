using Microsoft.AspNetCore.Components;

namespace TunnelSharp.Management.UI.Components;

/// <summary>
/// 组件基类，提供文化感知支持。
/// 语言切换通过 /api/set-culture 端点触发页面重载，无需轮询检测。
/// </summary>
public abstract class CultureAwareComponentBase : ComponentBase, IDisposable
{
    /// <summary>
    /// 释放资源。子类重写时必须调用 base.Dispose()。
    /// </summary>
    public virtual void Dispose()
    {
    }
}
