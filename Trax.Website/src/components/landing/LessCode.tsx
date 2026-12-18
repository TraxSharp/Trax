import DemoSection from "./DemoSection";
import OneChange from "./OneChange";
import WrittenTwice from "./WrittenTwice";

// The book's shop written twice, with Trax and by hand, counted line by line (WrittenTwice), and what one
// change to it costs on each side (OneChange). Placed after the features walk, which shows what the
// scenarios become; this shows what they save.
export default function LessCode() {
  return (
    <DemoSection
      title="With Trax and without"
      intro={
        <>
        <p>
          The same online shop is in the repository twice, with the same behaviour and the same tests: once with Trax, and
          once by hand in plain ASP.NET Core. Both are built and tested on every change. Every number below is the line
          count of real files. Open a row to see them.
        </p>
        <p>
          The Trax shop shows both ways of writing it. The checkout is a C# class, CheckoutMachine.cs, and returns are
          written as features with no class of their own. Either works, in the same app.
        </p>
        </>
      }
      links={[
        { href: "/docs/book", label: "How the shop is built, chapter by chapter" },
        { href: "/docs/reference/comparison", label: "Trax compared" },
      ]}
    >
      <WrittenTwice />
      <OneChange />
    </DemoSection>
  );
}
