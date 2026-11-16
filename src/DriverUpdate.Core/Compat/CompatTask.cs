using System;
using System.Threading;
using System.Threading.Tasks;

#if NET35
using TaskEx = System.Threading.Tasks.TaskEx;
#endif

namespace DriverUpdate.Core.Compat
{
    /// <summary>
    /// Ponto unico para Task.Run / Task.Delay / Task.FromResult.
    /// No net35 esses membros nao existem em System.Threading.Tasks.Task; quem os fornece e
    /// TaskEx do pacote AsyncBridge (mais a implementacao real de Task vinda de
    /// TaskParallelLibrary/System.Threading.dll). No net48 delegamos para a BCL.
    /// </summary>
    public static class CompatTask
    {
#if NET35
        public static Task Run(Action action)
        {
            return TaskEx.Run(action);
        }

        public static Task Run(Action action, CancellationToken cancellationToken)
        {
            return TaskEx.Run(action, cancellationToken);
        }

        public static Task<TResult> Run<TResult>(Func<TResult> function)
        {
            return TaskEx.Run(function);
        }

        public static Task<TResult> Run<TResult>(Func<TResult> function, CancellationToken cancellationToken)
        {
            return TaskEx.Run(function, cancellationToken);
        }

        public static Task<TResult> Run<TResult>(Func<Task<TResult>> function)
        {
            return TaskEx.Run(function);
        }

        public static Task Delay(int millisecondsDelay)
        {
            return TaskEx.Delay(millisecondsDelay);
        }

        public static Task Delay(TimeSpan delay)
        {
            return TaskEx.Delay(delay);
        }

        public static Task Delay(int millisecondsDelay, CancellationToken cancellationToken)
        {
            return TaskEx.Delay(millisecondsDelay, cancellationToken);
        }

        public static Task Delay(TimeSpan delay, CancellationToken cancellationToken)
        {
            return TaskEx.Delay(delay, cancellationToken);
        }

        public static Task<TResult> FromResult<TResult>(TResult result)
        {
            return TaskEx.FromResult(result);
        }

        /// <summary>
        /// Cria uma tarefa ja cancelada. Usado pelos shims de stream quando o token
        /// chega sinalizado (Task.FromCanceled nao existe no net35).
        /// SetCanceled e obrigatorio: o ctor OperationCanceledException(CancellationToken)
        /// nao existe no net35.
        /// </summary>
        public static Task<TResult> FromCanceled<TResult>(CancellationToken cancellationToken)
        {
            var tcs = new TaskCompletionSource<TResult>();
            tcs.SetCanceled();
            return tcs.Task;
        }

        public static Task FromCanceled(CancellationToken cancellationToken)
        {
            var tcs = new TaskCompletionSource<bool>();
            tcs.SetCanceled();
            return tcs.Task;
        }
#else
        public static Task Run(Action action)
        {
            return Task.Run(action);
        }

        public static Task Run(Action action, CancellationToken cancellationToken)
        {
            return Task.Run(action, cancellationToken);
        }

        public static Task<TResult> Run<TResult>(Func<TResult> function)
        {
            return Task.Run(function);
        }

        public static Task<TResult> Run<TResult>(Func<TResult> function, CancellationToken cancellationToken)
        {
            return Task.Run(function, cancellationToken);
        }

        public static Task<TResult> Run<TResult>(Func<Task<TResult>> function)
        {
            return Task.Run(function);
        }

        public static Task Delay(int millisecondsDelay)
        {
            return Task.Delay(millisecondsDelay);
        }

        public static Task Delay(TimeSpan delay)
        {
            return Task.Delay(delay);
        }

        public static Task Delay(int millisecondsDelay, CancellationToken cancellationToken)
        {
            return Task.Delay(millisecondsDelay, cancellationToken);
        }

        public static Task Delay(TimeSpan delay, CancellationToken cancellationToken)
        {
            return Task.Delay(delay, cancellationToken);
        }

        public static Task<TResult> FromResult<TResult>(TResult result)
        {
            return Task.FromResult(result);
        }

        public static Task<TResult> FromCanceled<TResult>(CancellationToken cancellationToken)
        {
            var tcs = new TaskCompletionSource<TResult>();
            tcs.SetCanceled();
            return tcs.Task;
        }

        public static Task FromCanceled(CancellationToken cancellationToken)
        {
            var tcs = new TaskCompletionSource<bool>();
            tcs.SetCanceled();
            return tcs.Task;
        }
#endif

        /// <summary>
        /// Aguarda a liberacao do semaforo sem bloquear a thread chamadora.
        /// SemaphoreSlim.WaitAsync() nao existe no net35, entao a espera bloqueante
        /// roda no pool e o await acontece sobre a Task resultante.
        /// </summary>
        public static Task WaitAsync(SemaphoreSlim semaphore)
        {
            if (semaphore == null) throw new ArgumentNullException("semaphore");

            var tcs = new TaskCompletionSource<bool>();
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    semaphore.Wait();
                    tcs.SetResult(true);
                }
                catch (Exception ex)
                {
                    tcs.SetException(ex);
                }
            });

            return tcs.Task;
        }
    }
}
