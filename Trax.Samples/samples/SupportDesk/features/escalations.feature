Feature: Escalations
  The customer behind an escalated ticket reports what the problem does to them, and how bad it is decides who takes
  it: a critical problem is an incident, anything less goes to engineering. A problem nobody can judge goes to
  engineering too, who will ask.

  Background:
    Given Ada is a customer
    And Ada has a ticket
    And Ada's ticket is escalated

  Scenario Outline: How bad the problem is decides who takes it
    When Ada reports "<impact>" on her ticket
    Then Ada's ticket is being assessed
    When <outcome>
    Then Ada's ticket <then>

    Examples:
      | impact                                                                   | outcome                     | then                |
      | Nobody in our company can log in, and our customers cannot place orders  | the problem is critical     | is an incident      |
      | The invoices we were sent show amounts we were never charged             | the problem is critical     | is an incident      |
      | Exports are slow for two of us, but they finish if we wait               | the problem is not critical | is with engineering |
      | Search ignores accents, so we search without them for now                | the problem is not critical | is with engineering |

  Scenario: An incident shows on the customer's tickets
    When Ada reports "Every order since this morning was lost" on her ticket
    Then Ada's ticket is being assessed
    When the problem is critical
    Then Ada's ticket is an incident
    And Ada's tickets show route "An incident"

  Scenario: An assessment that is unsure goes to engineering
    When Ada reports "it is weird" on her ticket
    Then Ada's ticket is being assessed
    When the assessment is unsure
    Then Ada's ticket is with engineering

  Scenario: An assessment that fails goes to engineering
    When Ada reports "Exports are slow for two of us" on her ticket
    Then Ada's ticket is being assessed
    When the assessment fails
    Then Ada's ticket is with engineering

  @in-memory
  Scenario: An assessment called off goes to engineering
    When Ada reports "Exports are slow for two of us" on her ticket
    Then Ada's ticket is being assessed
    When the assessment is called off
    Then Ada's ticket is with engineering
