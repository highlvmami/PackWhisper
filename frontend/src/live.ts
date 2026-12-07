// SignalR connection for the live event stream (packets in 50 ms batches + session status).
import * as signalR from '@microsoft/signalr';
import type { PacketBatch, SessionStatus, UpdateStatus } from './types';

export interface LiveHandlers {
  onPackets(batch: PacketBatch): void;
  onStatus(status: SessionStatus): void;
  onUpdate(status: UpdateStatus): void;
  onConnectionChange(connected: boolean): void;
}

export async function connectLive(handlers: LiveHandlers): Promise<signalR.HubConnection> {
  const connection = new signalR.HubConnectionBuilder()
    .withUrl('/hubs/capture')
    .withAutomaticReconnect({ nextRetryDelayInMilliseconds: (ctx) => Math.min(10_000, 500 * 2 ** ctx.previousRetryCount) })
    .configureLogging(signalR.LogLevel.Warning)
    .build();

  connection.on('packets', handlers.onPackets);
  connection.on('status', handlers.onStatus);
  connection.on('update', handlers.onUpdate);
  connection.onreconnecting(() => handlers.onConnectionChange(false));
  connection.onreconnected(() => handlers.onConnectionChange(true));
  connection.onclose(() => handlers.onConnectionChange(false));

  await connection.start();
  handlers.onConnectionChange(true);
  return connection;
}
