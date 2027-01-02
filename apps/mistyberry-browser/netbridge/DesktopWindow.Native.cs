using System.Runtime.InteropServices;

namespace MistyBerry.Browser.NetBridge;

/// <summary>
/// 仅在个人桌面的微桥接进程中使用系统 Xlib, 目标平台为 Linux x64
/// </summary>
internal sealed partial class DesktopWindow
{
    /// <summary>
    /// 打开容器环境指定的显示连接
    /// </summary>
    /// <param name="name">零表示仅使用进程的 DISPLAY</param>
    /// <returns>显示连接, 失败为零</returns>
    [LibraryImport("libX11.so.6")]
    private static partial nint XOpenDisplay(nint name);

    /// <summary>
    /// 关闭本进程的显示连接
    /// </summary>
    /// <param name="display">当前显示连接</param>
    /// <returns>关闭结果</returns>
    [LibraryImport("libX11.so.6")]
    private static partial int XCloseDisplay(nint display);

    /// <summary>
    /// 获取当前显示器的根窗口
    /// </summary>
    /// <param name="display">当前显示连接</param>
    /// <returns>根窗口编号</returns>
    [LibraryImport("libX11.so.6")]
    private static partial nuint XDefaultRootWindow(nint display);

    /// <summary>
    /// 解析窗口管理器协议名称
    /// </summary>
    /// <param name="display">当前显示连接</param>
    /// <param name="name">协议名称</param>
    /// <param name="existing">零允许创建</param>
    /// <returns>原子编号</returns>
    [LibraryImport("libX11.so.6", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nuint XInternAtom(nint display, string name, int existing);

    /// <summary>
    /// 有界读取窗口管理器公开属性
    /// </summary>
    /// <param name="display">当前显示连接</param>
    /// <param name="window">目标窗口</param>
    /// <param name="property">属性编号</param>
    /// <param name="offset">起始偏移</param>
    /// <param name="length">最大元素数</param>
    /// <param name="delete">零保留属性</param>
    /// <param name="type">期望类型</param>
    /// <param name="actualType">实际类型</param>
    /// <param name="format">元素位数</param>
    /// <param name="count">有效元素个数</param>
    /// <param name="remaining">剩余字节数</param>
    /// <param name="data">结果缓冲区, 使用后释放</param>
    /// <returns>零表示成功</returns>
    [LibraryImport("libX11.so.6")]
    private static partial int XGetWindowProperty(nint display, nuint window, nuint property, nint offset, nint length, int delete, nuint type, out nuint actualType, out int format, out nuint count, out nuint remaining, out nint data);

    /// <summary>
    /// 释放属性查询返回的内存
    /// </summary>
    /// <param name="data">库分配的非空地址</param>
    /// <returns>释放结果</returns>
    [LibraryImport("libX11.so.6")]
    private static partial int XFree(nint data);

    /// <summary>
    /// 将窗口原点转换为虚拟显示器绝对坐标
    /// </summary>
    /// <param name="display">当前显示连接</param>
    /// <param name="source">源窗口</param>
    /// <param name="target">根窗口</param>
    /// <param name="x">源横坐标</param>
    /// <param name="y">源纵坐标</param>
    /// <param name="left">绝对横坐标</param>
    /// <param name="top">绝对纵坐标</param>
    /// <param name="child">坐标所在子窗口</param>
    /// <returns>非零表示成功</returns>
    [LibraryImport("libX11.so.6")]
    private static partial int XTranslateCoordinates(nint display, nuint source, nuint target, int x, int y, out int left, out int top, out nuint child);

    /// <summary>
    /// 向窗口管理器发送合成的状态改变请求
    /// </summary>
    /// <param name="display">当前显示连接</param>
    /// <param name="window">根窗口</param>
    /// <param name="propagate">是否传递事件</param>
    /// <param name="mask">订阅掩码</param>
    /// <param name="message">本进程构造的客户端消息</param>
    /// <returns>非零表示已提交</returns>
    [LibraryImport("libX11.so.6")]
    private static partial int XSendEvent(nint display, nuint window, int propagate, nint mask, nint message);

    /// <summary>
    /// 恢复已最小化的主窗口
    /// </summary>
    /// <param name="display">当前显示连接</param>
    /// <param name="window">目标窗口</param>
    /// <returns>请求提交结果</returns>
    [LibraryImport("libX11.so.6")]
    private static partial int XMapRaised(nint display, nuint window);

    /// <summary>
    /// 将普通窗口重新贴合虚拟屏幕
    /// </summary>
    /// <param name="display">当前显示连接</param>
    /// <param name="window">目标窗口</param>
    /// <param name="x">左侧像素数</param>
    /// <param name="y">顶部像素数</param>
    /// <param name="width">窗口宽度</param>
    /// <param name="height">窗口高度</param>
    /// <returns>请求提交结果</returns>
    [LibraryImport("libX11.so.6")]
    private static partial int XMoveResizeWindow(nint display, nuint window, int x, int y, uint width, uint height);

    /// <summary>
    /// 提交待处理的窗口管理消息
    /// </summary>
    /// <param name="display">当前显示连接</param>
    /// <returns>提交结果</returns>
    [LibraryImport("libX11.so.6")]
    private static partial int XFlush(nint display);

    /// <summary>
    /// 容忍查询期间窗口已销毁的异步错误
    /// </summary>
    /// <param name="callback">非托管回调地址</param>
    /// <returns>原错误处理函数地址</returns>
    [LibraryImport("libX11.so.6")]
    private static partial nint XSetErrorHandler(nint callback);
}
