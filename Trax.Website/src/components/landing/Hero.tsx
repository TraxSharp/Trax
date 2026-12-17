import Link from "next/link";

export default function Hero() {
  return (
    <section className="relative overflow-hidden border-b border-border">
      <div className="mx-auto max-w-7xl px-4 pb-16 pt-16 sm:px-8 lg:pt-20">
        <div className="flex flex-col items-center text-center">
          <div className="max-w-3xl">
            <h1 className="text-balance text-4xl font-bold leading-[1.15] tracking-tight text-text-primary sm:text-5xl lg:text-[44px] xl:text-5xl">
              one description of your app, for the whole team
            </h1>
            <p className="mx-auto mt-6 max-w-2xl text-lg leading-relaxed text-text-secondary">
              Write how your app behaves in plain English. Trax runs it on a .NET server, and every client, in any
              language, gets the same rules.
            </p>
            <div className="mt-10 flex flex-wrap items-center justify-center gap-4">
              <Link
                href="/docs/getting-started"
                className="rounded-md bg-accent px-5 py-2.5 text-sm font-medium text-accent-ink transition-colors hover:bg-accent-hover"
              >
                Get started
              </Link>
              <Link
                href="/docs/introduction"
                className="text-sm font-medium text-accent transition-colors hover:text-accent-hover"
              >
                Trax in five minutes &rarr;
              </Link>
              <a
                href="https://github.com/TraxSharp/Trax"
                target="_blank"
                rel="noopener noreferrer"
                className="text-sm font-medium text-text-muted transition-colors hover:text-text-secondary"
              >
                github.com/TraxSharp/Trax &rarr;
              </a>
            </div>
            <p className="mt-8 font-mono text-xs leading-relaxed text-text-muted">
              $ dotnet new install Trax.Samples.Templates
              <br />
              $ dotnet new trax-hub -n MyApp
            </p>
          </div>
        </div>
      </div>
    </section>
  );
}
