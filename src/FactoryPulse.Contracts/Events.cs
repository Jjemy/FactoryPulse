namespace FactoryPulse.Contracts;

// Integration events published on RabbitMQ (MassTransit creates one fanout exchange per type).

public sealed record UnitsProduced(string MachineId, string LineId, int Units, DateTime At);

public sealed record MachineFault(string MachineId, string LineId, string Reason, double Temperature, double Vibration, DateTime At);

public sealed record MachineRepaired(string MachineId, string LineId, Guid TicketId, DateTime At);

public sealed record WorkOrderCompleted(Guid WorkOrderId, string LineId, string Product, int Quantity, DateTime At);

public sealed record MaterialsRestocked(string Sku, double Quantity, DateTime At);
