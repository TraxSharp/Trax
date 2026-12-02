Feature: Triaging a ticket
  A customer writes in, and the ticket goes where what they wrote says it should: a refund to the refunds team, an
  outage or a break-in to an escalation, a how-to question to the help centre's article. The decider judges the
  message; these scenarios say where each answer goes. The refunds team pays back at most 200 without a person, so a
  larger refund goes to a person however sure the decider is.

  Background:
    Given Ada is a customer
    And Ada has a ticket

  Scenario: A small refund goes to the refunds team
    When Ada asks for "40" back on her ticket
    Then Ada's ticket is new
    And Ada's tickets show refund "40"
    When Ada sends her ticket saying "I was charged twice for order 1182, I want my money back"
    Then Ada's ticket is being triaged
    When the ticket goes to refunds
    Then Ada's ticket is with refunds
    And Ada's tickets show route "With the refunds team"

  Scenario: A refund over the limit goes to a person
    When Ada asks for "450" back on her ticket
    Then Ada's ticket is new
    And Ada's tickets show refund "450"
    When Ada sends her ticket saying "My new laptop arrived with a cracked screen. I want a full refund, not a repair."
    Then Ada's ticket is being triaged
    When the ticket goes to a person
    Then Ada's ticket is with a person
    And Ada's tickets show route "With a person"

  Scenario Outline: What the ticket says decides where it goes
    When Ada sends her ticket saying "<message>"
    Then Ada's ticket is being triaged
    When <outcome>
    Then Ada's ticket <then>

    Examples:
      | message                                                                          | outcome                    | then             |
      | The dashboard has been down since 9am and none of my team can log in             | the ticket is escalated    | is escalated     |
      | Someone logged in to my account from another country and changed my password    | the ticket is escalated    | is escalated     |
      | How do I change the email address on my account?                                 | the ticket gets an article | has an answer    |
      | Where do I find my invoices? I need last month's for my accountant               | the ticket gets an article | has an answer    |
      | Please cancel order 2231 and refund me, it never shipped                         | the ticket goes to refunds | is with refunds  |
      | My card was charged but the order page says the payment failed                  | the ticket goes to refunds | is with refunds  |

  Scenario: A ticket that says too little goes to a person
    When Ada sends her ticket saying "hello? is anyone there"
    Then Ada's ticket is being triaged
    When the triage is unsure
    Then Ada's ticket is with a person

  Scenario: A triage that fails goes to a person
    When Ada sends her ticket saying "I was charged twice for order 1182, I want my money back"
    Then Ada's ticket is being triaged
    When the triage fails
    Then Ada's ticket is with a person

  @in-memory
  Scenario: A triage called off goes to a person
    When Ada sends her ticket saying "I was charged twice for order 1182, I want my money back"
    Then Ada's ticket is being triaged
    When the triage is called off
    Then Ada's ticket is with a person

  Scenario: A customer closes a ticket the help centre answered
    Given Ada's ticket has an answer
    When Ada closes her ticket
    Then Ada's ticket is closed
    And Ada's tickets show route "Closed"
