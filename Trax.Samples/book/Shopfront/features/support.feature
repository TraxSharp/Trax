Feature: The support agent drafts returns from customer emails
  A customer who writes in about an order has the return filled in and sent for them by the
  support agent, from what the email says. The agent makes only the moves the features grant it:
  it fills in and sends a customer's return, and staff decide what the check cannot.

  Background:
    Given Ada is a customer
    And Sam is the support agent
    And Bo is a staff member
    And Ada has a return

  Scenario: The agent fills in a return from the customer's email
    When Sam fills in Ada's return for order "3f2b8c1e-5d4a-4f7b-9c2e-1a6d8e0b7f45" because "It arrived broken"
    Then Ada's return is a draft
    And Ada's returns show reason "It arrived broken"

  Scenario: The agent sends a return with a reason to be checked
    Given Ada's return has a reason
    When Sam sends Ada's return
    Then Ada's return is being checked

  Scenario: The agent cannot send a return with no reason
    Given Ada's return has no reason
    When Sam sends Ada's return
    Then Sam is told "Say why you are sending it back."
    And Ada's return is still a draft

  Scenario: The agent may not accept a return
    Given Ada's return could not be checked
    When Sam accepts Ada's return
    Then Sam is not allowed

  # The check and the refund are runs on the worker, which the tests do not start.
  @in-memory
  Scenario: Staff accept a return the agent sent and the check could not decide
    Given Ada's return has a reason
    When Sam sends Ada's return
    Then Ada's return is being checked
    When the return cannot be checked
    Then Ada's return could not be checked
    When Bo accepts Ada's return
    Then Ada's return is being refunded
    When the refund is scheduled
    Then Ada's return is accepted
