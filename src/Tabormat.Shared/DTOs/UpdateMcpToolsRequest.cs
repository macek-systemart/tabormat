using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

/// <summary>The tools of the MCP server to switch on or off; a tool not named stays as it is.</summary>
public class UpdateMcpToolsRequest
{
    public const int MaxTools = 200;

    [Required]
    [MaxLength(MaxTools, ErrorMessage = "Najednou lze přepnout nejvýše 200 nástrojů.")]
    public List<McpToolSwitchRequest> Tools { get; set; } = [];
}

/// <summary>One tool and whether it is on.</summary>
public class McpToolSwitchRequest
{
    [Required(ErrorMessage = "Název nástroje je povinný.")]
    [MaxLength(64, ErrorMessage = "Název nástroje je příliš dlouhý.")]
    public string Name { get; set; } = string.Empty;

    public bool Enabled { get; set; }
}
