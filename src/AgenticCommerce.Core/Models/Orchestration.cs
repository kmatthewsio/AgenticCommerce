using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AgenticCommerce.Core.Models;

/// <summary>
/// Database entity for multi-agent orchestration sessions
/// </summary>
[Table("orchestrations")]
public class OrchestrationEntity
{
    [Key]
    [Column("id")]
    [MaxLength(100)]
    public string Id { get; set; } = string.Empty; // "orch_{guid}"

    [Column("organization_id")]
    public Guid? OrganizationId { get; set; }

    [Required]
    [Column("original_task")]
    [MaxLength(2000)]
    public string OriginalTask { get; set; } = string.Empty;

    [Column("decomposed_tasks")]
    public string? DecomposedTasksJson { get; set; } // JSON array of subtasks

    [Required]
    [Column("total_budget", TypeName = "decimal(18,8)")]
    public decimal TotalBudget { get; set; }

    [ConcurrencyCheck]
    [Column("remaining_budget", TypeName = "decimal(18,8)")]
    public decimal RemainingBudget { get; set; }

    [Column("total_spent", TypeName = "decimal(18,8)")]
    public decimal TotalSpent { get; set; }

    [Required]
    [Column("status")]
    [MaxLength(50)]
    public string Status { get; set; } = "Pending"; // Pending, Running, Completed, Failed, Cancelled

    [Column("result")]
    public string? Result { get; set; }

    [Column("error_message")]
    public string? ErrorMessage { get; set; }

    [Column("trace_id")]
    public Guid? TraceId { get; set; } // LangSmith parent trace

    [Required]
    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("started_at")]
    public DateTime? StartedAt { get; set; }

    [Column("completed_at")]
    public DateTime? CompletedAt { get; set; }

    // Navigation properties
    [ForeignKey(nameof(OrganizationId))]
    public virtual Organization? Organization { get; set; }

    public virtual ICollection<WorkerExecutionEntity> WorkerExecutions { get; set; } = new List<WorkerExecutionEntity>();
}

/// <summary>
/// Database entity for tracking individual worker agent executions within an orchestration
/// </summary>
[Table("worker_executions")]
public class WorkerExecutionEntity
{
    [Key]
    [Column("id")]
    public int Id { get; set; }

    [Required]
    [Column("orchestration_id")]
    [MaxLength(100)]
    public string OrchestrationId { get; set; } = string.Empty;

    [Required]
    [Column("worker_type")]
    [MaxLength(50)]
    public string WorkerType { get; set; } = string.Empty; // Research, Payment, Http, Analysis

    [Required]
    [Column("subtask")]
    [MaxLength(2000)]
    public string Subtask { get; set; } = string.Empty;

    [Column("allocated_budget", TypeName = "decimal(18,8)")]
    public decimal AllocatedBudget { get; set; }

    [Column("amount_spent", TypeName = "decimal(18,8)")]
    public decimal AmountSpent { get; set; }

    [Required]
    [Column("status")]
    [MaxLength(50)]
    public string Status { get; set; } = "Pending"; // Pending, Running, Completed, Failed

    [Column("result")]
    public string? Result { get; set; }

    [Column("error_message")]
    public string? ErrorMessage { get; set; }

    [Column("trace_id")]
    public Guid? TraceId { get; set; } // LangSmith child trace

    [Column("execution_order")]
    public int ExecutionOrder { get; set; }

    [Required]
    [Column("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Column("started_at")]
    public DateTime? StartedAt { get; set; }

    [Column("completed_at")]
    public DateTime? CompletedAt { get; set; }

    // Navigation property
    [ForeignKey(nameof(OrchestrationId))]
    public virtual OrchestrationEntity Orchestration { get; set; } = null!;
}

/// <summary>
/// Orchestration status enum
/// </summary>
public enum OrchestrationStatus
{
    Pending,
    Running,
    Completed,
    Failed,
    Cancelled
}

/// <summary>
/// Worker type enum
/// </summary>
public enum WorkerType
{
    Research,
    Payment,
    Http,
    Analysis
}

/// <summary>
/// Configuration for worker agents
/// </summary>
public class WorkerAgentConfig
{
    public string Type { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string SystemPrompt { get; set; } = string.Empty;
    public List<string> EnabledPlugins { get; set; } = new();
    public decimal? MaxBudgetPerTask { get; set; }
}

/// <summary>
/// Subtask definition from coordinator decomposition
/// </summary>
public class SubtaskDefinition
{
    public int Id { get; set; }
    public string Worker { get; set; } = string.Empty;
    public string Task { get; set; } = string.Empty;
    public decimal Budget { get; set; }
    public List<int> DependsOn { get; set; } = new();
}

/// <summary>
/// Task decomposition plan from coordinator
/// </summary>
public class TaskDecompositionPlan
{
    public string Reasoning { get; set; } = string.Empty;
    public List<SubtaskDefinition> Subtasks { get; set; } = new();
}
