// Se paraleliza por clases: los métodos de una clase se ejecutan en orden y las clases, a la vez. Las clases con una
// instalación o un repositorio compartidos por sus métodos (comparan HEAD, reutilizan nombres) no necesitan
// [DoNotParallelize]; solo lo llevan las que tocan estado del proceso, como las variables de entorno.
[assembly: Parallelize(Scope = ExecutionScope.ClassLevel)]
