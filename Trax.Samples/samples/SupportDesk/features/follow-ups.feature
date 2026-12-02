Feature: Following up
  A customer who writes again about a ticket a person has, or an answer that did not help, is read for whether they are
  upset. An upset customer goes to a team lead; anyone else stays with, or goes to, a person.

  Background:
    Given Ada is a customer
    And Ada has a ticket

  Scenario: An upset customer goes to a team lead
    Given Ada's ticket is with a person
    When Ada follows up on her ticket saying "This is the third time I have written. Nobody has answered and I am cancelling my subscription."
    Then Ada's ticket is being read
    When the customer is upset
    Then Ada's ticket is with a team lead
    And Ada's tickets show route "With a team lead"

  Scenario: A calm follow-up stays with the person
    Given Ada's ticket is with a person
    When Ada follows up on her ticket saying "Thanks for looking into it. I found the order number, it is 1182."
    Then Ada's ticket is being read
    When the customer is calm
    Then Ada's ticket is with a person

  Scenario: An article that did not help goes to a person
    Given Ada's ticket has an answer
    When Ada follows up on her ticket saying "I followed the article but my invoices page is still empty."
    Then Ada's ticket is being read
    When the customer is calm
    Then Ada's ticket is with a person

  Scenario: A reading that fails stays with the person
    Given Ada's ticket is with a person
    When Ada follows up on her ticket saying "Any news on this?"
    Then Ada's ticket is being read
    When the reading fails
    Then Ada's ticket is with a person

  @in-memory
  Scenario: A reading called off stays with the person
    Given Ada's ticket is with a person
    When Ada follows up on her ticket saying "Any news on this?"
    Then Ada's ticket is being read
    When the reading is called off
    Then Ada's ticket is with a person

  Scenario: A customer closes a ticket a person has
    Given Ada's ticket is with a person
    When Ada closes her ticket
    Then Ada's ticket is closed
