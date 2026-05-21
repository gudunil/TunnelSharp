using System.Security.Cryptography;
using System.Text;

namespace TunnelSharp.Shared.P2P;

/// <summary>
/// TURN 长期凭证机制认证器，实现 RFC 5389 Section 10.2
/// 认证流程：
/// 1. 客户端发送请求（无认证属性）
/// 2. 服务器返回 401 Unauthorized，包含 REALM 和 NONCE
/// 3. 客户端使用 REALM 和 NONCE 重新计算凭证并重发请求
/// 密钥计算：key = MD5(username:realm:password)
/// 响应计算：HMAC-SHA256(key, nonce)
/// </summary>
public sealed class TurnAuth
{
    private readonly string _username;
    private readonly string _credential;
    private string _realm = string.Empty;
    private string _nonce = string.Empty;
    private byte[]? _cachedKey;

    /// <summary>当前认证域</summary>
    public string Realm => _realm;

    /// <summary>当前服务器 Nonce</summary>
    public string Nonce => _nonce;

    /// <summary>是否已获取认证参数（REALM 和 NONCE）</summary>
    public bool HasAuthParameters => !string.IsNullOrEmpty(_realm) && !string.IsNullOrEmpty(_nonce);

    /// <summary>
    /// 创建 TURN 认证器
    /// </summary>
    /// <param name="username">TURN 用户名</param>
    /// <param name="credential">TURN 密码/凭据</param>
    public TurnAuth(string username, string credential)
    {
        _username = username;
        _credential = credential;
    }

    /// <summary>
    /// 从 401 响应中提取 REALM 和 NONCE 属性
    /// </summary>
    /// <param name="attributes">STUN 响应属性列表</param>
    /// <exception cref="InvalidDataException">缺少必要的 REALM 或 NONCE 属性</exception>
    public void UpdateFromUnauthorized(IReadOnlyList<StunAttribute> attributes)
    {
        string? realm = null;
        string? nonce = null;

        foreach (var attr in attributes)
        {
            if (attr.Type == (ushort)TurnAttributeType.Realm)
                realm = Encoding.UTF8.GetString(attr.Value);
            else if (attr.Type == (ushort)TurnAttributeType.Nonce)
                nonce = Encoding.UTF8.GetString(attr.Value);
        }

        if (string.IsNullOrEmpty(realm))
            throw new InvalidDataException("401 response missing REALM attribute");
        if (string.IsNullOrEmpty(nonce))
            throw new InvalidDataException("401 response missing NONCE attribute");

        _realm = realm;
        _nonce = nonce;
        _cachedKey = null;
    }

    /// <summary>
    /// 计算长期凭证密钥：MD5(username:realm:password)
    /// </summary>
    /// <returns>16 字节 MD5 哈希密钥</returns>
    public byte[] ComputeKey()
    {
        if (_cachedKey is not null)
            return _cachedKey;

        var input = $"{_username}:{_realm}:{_credential}";
        var inputBytes = Encoding.UTF8.GetBytes(input);

        _cachedKey = MD5.HashData(inputBytes);
        return _cachedKey;
    }

    /// <summary>
    /// 计算 HMAC-SHA256 消息完整性校验
    /// </summary>
    /// <param name="message">待校验的 STUN 消息字节（含 MESSAGE-INTEGRITY 占位）</param>
    /// <returns>20 字节 HMAC-SHA256 截断值</returns>
    public byte[] ComputeMessageIntegrity(ReadOnlySpan<byte> message)
    {
        var key = ComputeKey();
        var hmac = HMACSHA256.HashData(key, message);
        var result = new byte[20];
        hmac.AsSpan(0, 20).CopyTo(result);
        return result;
    }

    /// <summary>
    /// 构建 USERNAME 属性值
    /// </summary>
    /// <returns>用户名 UTF-8 字节</returns>
    public byte[] GetUsernameBytes() => Encoding.UTF8.GetBytes(_username);

    /// <summary>
    /// 构建 REALM 属性值
    /// </summary>
    /// <returns>域 UTF-8 字节</returns>
    public byte[] GetRealmBytes() => Encoding.UTF8.GetBytes(_realm);

    /// <summary>
    /// 构建 NONCE 属性值
    /// </summary>
    /// <returns>Nonce UTF-8 字节</returns>
    public byte[] GetNonceBytes() => Encoding.UTF8.GetBytes(_nonce);
}

/// <summary>
/// TURN 扩展属性类型，定义 RFC 5766 中的属性编码
/// </summary>
public enum TurnAttributeType : ushort
{
    /// <summary>REQUESTED-TRANSPORT 属性 (0x0019)，请求的传输协议</summary>
    RequestedTransport = 0x0019,

    /// <summary>LIFETIME 属性 (0x000D)，分配生命周期</summary>
    Lifetime = 0x000D,

    /// <summary>XOR-RELAYED-ADDRESS 属性 (0x0016)，XOR 编码的中继地址</summary>
    XorRelayedAddress = 0x0016,

    /// <summary>XOR-PEER-ADDRESS 属性 (0x0012)，XOR 编码的对端地址</summary>
    XorPeerAddress = 0x0012,

    /// <summary>CHANNEL-NUMBER 属性 (0x000C)，通道号</summary>
    ChannelNumber = 0x000C,

    /// <summary>DATA 属性 (0x0013)，Send/Data Indication 中的数据</summary>
    Data = 0x0013,

    /// <summary>REALM 属性 (0x0014)，认证域</summary>
    Realm = 0x0014,

    /// <summary>NONCE 属性 (0x0015)，服务器 Nonce</summary>
    Nonce = 0x0015,

    /// <summary>USERNAME 属性 (0x0006)，用户名</summary>
    Username = 0x0006,

    /// <summary>MESSAGE-INTEGRITY 属性 (0x0008)，消息完整性校验</summary>
    MessageIntegrity = 0x0008,

    /// <summary>FINGERPRINT 属性 (0x8028)，消息指纹</summary>
    Fingerprint = 0x8028,

    /// <summary>REQUESTED-ADDRESS-FAMILY 属性 (0x001A)，请求的地址族</summary>
    RequestedAddressFamily = 0x001A,

    /// <summary>EVEN-PORT 属性 (0x0018)，偶数端口请求</summary>
    EvenPort = 0x0018,

    /// <summary>RESERVATION-TOKEN 属性 (0x0022)，预留令牌</summary>
    ReservationToken = 0x0022,

    /// <summary>DONT-FRAGMENT 属性 (0x001B)，禁止分片标志</summary>
    DontFragment = 0x001B
}

/// <summary>
/// TURN 消息类型，扩展 RFC 5389 定义 TURN 特定消息
/// </summary>
public enum TurnMessageType : ushort
{
    /// <summary>Allocate 请求 (0x0003)</summary>
    AllocateRequest = 0x0003,

    /// <summary>Allocate 成功响应 (0x0103)</summary>
    AllocateSuccessResponse = 0x0103,

    /// <summary>Allocate 错误响应 (0x0113)</summary>
    AllocateErrorResponse = 0x0113,

    /// <summary>Refresh 请求 (0x0004)</summary>
    RefreshRequest = 0x0004,

    /// <summary>Refresh 成功响应 (0x0104)</summary>
    RefreshSuccessResponse = 0x0104,

    /// <summary>Refresh 错误响应 (0x0114)</summary>
    RefreshErrorResponse = 0x0114,

    /// <summary>CreatePermission 请求 (0x0008)</summary>
    CreatePermissionRequest = 0x0008,

    /// <summary>CreatePermission 成功响应 (0x0108)</summary>
    CreatePermissionSuccessResponse = 0x0108,

    /// <summary>CreatePermission 错误响应 (0x0118)</summary>
    CreatePermissionErrorResponse = 0x0118,

    /// <summary>ChannelBind 请求 (0x0009)</summary>
    ChannelBindRequest = 0x0009,

    /// <summary>ChannelBind 成功响应 (0x0109)</summary>
    ChannelBindSuccessResponse = 0x0109,

    /// <summary>ChannelBind 错误响应 (0x0119)</summary>
    ChannelBindErrorResponse = 0x0119,

    /// <summary>Send Indication (0x0016)，无确认的数据发送</summary>
    SendIndication = 0x0016,

    /// <summary>Data Indication (0x0017)，服务器转发的数据</summary>
    DataIndication = 0x0017
}
