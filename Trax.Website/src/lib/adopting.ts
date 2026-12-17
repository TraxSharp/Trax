// The questions a team asks before it adds Trax to an app it already has, answered in a line each, with the docs page
// that says it in full. tests/adopting.test.ts checks every link is a docs page that exists.

export interface Answer {
  question: string;
  answer: string;
  href: string;
  label: string;
}

export const answers: Answer[] = [
  {
    question: "What does it need?",
    answer:
      "The .NET 10 SDK. A workflow runs in your process with nothing else; Postgres or SQLite keeps its runs, RabbitMQ carries them between processes, and GraphQL is there when you expose them. Each is a package you add when you need it.",
    href: "/docs/getting-started",
    label: "Quick start",
  },
  {
    question: "Can we start with one part of an app we already have?",
    answer:
      "Yes. Trax goes into an existing ASP.NET Core app with a few lines in Program.cs. Move one workflow first, run it in-process, and leave the rest of the app as it is.",
    href: "/docs/getting-started",
    label: "Start with one workflow",
  },
  {
    question: "Do we have to write features?",
    answer:
      "No. The shop's checkout is a C# class and its returns are written as features. Both run on the same server and show in the same console, so a team can use whichever suits each part.",
    href: "/docs/reference/feature-files",
    label: "What a feature can say",
  },
  {
    question: "How do our sign-in and roles fit?",
    answer:
      "Trax reads the caller from your identity provider's token. Google, Auth0, Entra, Cognito and Okta work with the default; where your roles live in another claim, you write a short resolver.",
    href: "/docs/security/write-a-jwt-principal-resolver",
    label: "Map your provider's claims",
  },
  {
    question: "What can a caller reach by default?",
    answer:
      "Nothing. Every operation the server exposes says who may call it, and a server where one does not refuses to start. An action a feature does not give to anyone is not served at all.",
    href: "/docs/security/authorization-rules",
    label: "Authorization rules",
  },
  {
    question: "What if we take it out later?",
    answer:
      "Trax keeps its records in tables of its own, in a trax schema on Postgres, and never writes to yours. Your data stays where it is, and the run history goes when that schema does.",
    href: "/docs/effect/metadata",
    label: "What Trax stores",
  },
  {
    question: "Who looks after it, and how stable is it?",
    answer:
      "Trax is developed in the open on GitHub under the MIT licence. Every package releases at one version, and each release says what it changes.",
    href: "/docs/reference/versioning",
    label: "Versioning and stability",
  },
];
