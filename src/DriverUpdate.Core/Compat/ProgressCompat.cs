// Polyfill de IProgress<T>/Progress<T> para o alvo net35.
// Nem o runtime 3.5, nem AsyncBridge, nem TaskParallelLibrary expoem esses tipos.
// Declaramos no namespace System para que o codigo de chamada (new Progress<int>(...),
// parametros IProgress<T>) funcione sem alteracao nos dois alvos. Em net48 o arquivo
// compila vazio e valem os tipos reais da BCL.
#if NET35
using System.Threading;

namespace System
{
    public interface IProgress<in T>
    {
        void Report(T value);
    }

    /// <summary>
    /// Reproduz o comportamento de System.Progress&lt;T&gt; do .NET 4.5+: se houver
    /// SynchronizationContext no momento da construcao, o callback e despachado nele
    /// (UI thread); caso contrario roda na thread pool.
    /// Obs.: sem o evento ProgressChanged do original — EventHandler&lt;T&gt; no CLR 2.0 exige
    /// T : EventArgs, o que impediria Progress&lt;int&gt;. O projeto usa apenas o construtor
    /// com Action&lt;T&gt;, entao a diferenca nao afeta o codigo.
    /// </summary>
    public class Progress<T> : IProgress<T>
    {
        private readonly Action<T> _handler;
        private readonly SynchronizationContext _synchronizationContext;

        public Progress()
            : this(null)
        {
        }

        public Progress(Action<T> handler)
        {
            _handler = handler;
            _synchronizationContext = SynchronizationContext.Current;
        }

        protected virtual void OnReport(T value)
        {
            if (_handler != null)
            {
                _handler(value);
            }
        }

        void IProgress<T>.Report(T value)
        {
            Report(value);
        }

        private void Report(T value)
        {
            if (_synchronizationContext != null)
            {
                _synchronizationContext.Post(delegate { OnReport(value); }, null);
            }
            else
            {
                ThreadPool.QueueUserWorkItem(delegate { OnReport(value); });
            }
        }
    }
}
#endif
