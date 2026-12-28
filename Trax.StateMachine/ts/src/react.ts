/**
 * `@traxsharp/state-machine/react`: the hook that drives one instance of a machine the server owns. The server applies
 * every transition; the twin only predicts it.
 */
export {
  useServerMachine,
  type UseServerMachineOptions,
  type UseServerMachineResult,
} from './server/useServerMachine';

export {
  useRememberedMachine,
  type UseRememberedMachineOptions,
  type UseRememberedMachineResult,
} from './server/useRememberedMachine';

export {
  createMachineHooks,
  createRunProgressHook,
  createViewHook,
  type MachineHooks,
  type RunProgressView,
  type ViewState,
} from './server/traxHooks';
