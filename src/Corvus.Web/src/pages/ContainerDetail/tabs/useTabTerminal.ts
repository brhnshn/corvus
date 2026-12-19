import { useContainerTerminal } from '../../Containers/useContainerTerminal';

export function useTabTerminal(containerId: string) {
  const session = useContainerTerminal(containerId);
  return { ...session, connectTerminal: session.handleReconnect };
}
