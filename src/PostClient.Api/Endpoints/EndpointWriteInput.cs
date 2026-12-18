using System.ComponentModel;
using PostClient.Core;

namespace PostClient.Api;

public class EndpointWriteInput : EndpointDetail
{
    [Description("分组名。优先于旧参数 tag，空字符串清除分组")]
    public string? Group { get; set; }

    [Description("版本备注。用一两句话说明变更、默认行为及调用方是否需要调整，最多 1000 字符")]
    public string? ChangeNote { get; set; }

    public static string? ValidateNote(string? note) =>
        note?.Trim().Length > 1000 ? "变更备注不能超过 1000 个字符" : null;
}
